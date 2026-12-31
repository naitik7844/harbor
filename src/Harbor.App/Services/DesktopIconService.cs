using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

public sealed record DesktopIconTidyResult(bool Success, int Total, int Placed, int OffGrid, bool BackupCreated, string? Error);

public sealed record DesktopIconRestoreResult(bool Success, int Total, int Restored, string? Error);

/// <summary>One live desktop icon: its shell identity (path or ::{CLSID}), label and grid cell origin.</summary>
public sealed record DesktopIconInfo(string Id, string Name, int X, int Y);

/// <summary>
/// A consistent snapshot of the desktop icon view: items, grid spacing, resolved grid anchor and
/// the primary work area, all in physical pixels. Used by the macOS-style desktop icon overlay.
/// </summary>
public sealed record DesktopIconViewSnapshot(
    IReadOnlyList<DesktopIconInfo> Items,
    int SpacingX,
    int SpacingY,
    int AnchorX,
    int AnchorY,
    GridRect WorkArea);

/// <summary>
/// Arranges the Windows desktop icons on the shell's own grid without touching any file: the icons
/// are read and moved through the live desktop view's documented IFolderView interface (the same
/// grid Explorer snaps to, read from GetSpacing/GetItemPosition), packed column-major from the
/// top-left of the work area, and kept out of the cells the Dock occupies.
///
/// Before the first move the current positions are saved once to
/// %APPDATA%\Harbor\desktop-icons-backup.json so "Restore Icon Layout" in the tray menu can put
/// every icon back. All COM work happens in-process on the caller's STA thread; nothing is sent
/// to the desktop listview window and nothing deletes, renames or hides icons.
/// </summary>
public sealed class DesktopIconService
{
    private const int BatchSize = 128;
    private const int VerifyAttempts = 10;
    private const int VerifyDelayMs = 120;
    private const int FallbackSpacingDipX = 76;
    private const int FallbackSpacingDipY = 82;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly object _gate = new();
    private readonly string _backupPath;

    public DesktopIconService(string? directory = null)
    {
        var folder = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Harbor");
        _backupPath = Path.Combine(folder, "desktop-icons-backup.json");
    }

    /// <summary>True once the original icon layout has been backed up.</summary>
    public bool HasBackup
    {
        get
        {
            try
            {
                lock (_gate)
                {
                    return LoadBackup() is not null;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Packs every desktop icon onto the clean grid, skipping cells that intersect the Dock's
    /// reserved rectangle. Returns the verification result (how many icons ended up on their
    /// planned cell). Never throws.
    /// </summary>
    public DesktopIconTidyResult Tidy(GridRect? dockReserved)
    {
        lock (_gate)
        {
            IShellView? view = null;
            List<DesktopItem>? items = null;
            try
            {
                if (!ShellMenuNative.TryGetDesktopShellView(out view) || view is null)
                {
                    return Failed("the desktop view is not available");
                }

                if (view is not IFolderView folderView)
                {
                    return Failed("the desktop view does not expose its item view");
                }

                var spacing = ReadSpacing(folderView, view);
                items = ReadItems(folderView);
                if (items.Count == 0)
                {
                    return new DesktopIconTidyResult(true, 0, 0, 0, false, null);
                }

                var workRect = NativeMethods.GetPrimaryMonitorWorkArea();
                var work = new GridRect(workRect.Left, workRect.Top, workRect.Right, workRect.Bottom);
                var (anchorX, anchorY) = DesktopIconLayout.ResolveAnchor(
                    work,
                    spacing.X,
                    spacing.Y,
                    items.Min(i => i.X),
                    items.Min(i => i.Y));
                var reserved = dockReserved is { } dock ? new[] { dock } : null;
                var plan = DesktopIconLayout.Plan(
                    items.Count,
                    work,
                    anchorX,
                    anchorY,
                    spacing.X,
                    spacing.Y,
                    reserved);

                if (plan.Count < items.Count)
                {
                    return new DesktopIconTidyResult(
                        false,
                        items.Count,
                        0,
                        items.Count,
                        false,
                        $"only {plan.Count} of {items.Count} grid cells fit on screen");
                }

                var pending = new List<MoveRequest>();
                for (var i = 0; i < items.Count; i++)
                {
                    if (items[i].X != plan[i].X || items[i].Y != plan[i].Y)
                    {
                        pending.Add(new MoveRequest(items[i], plan[i]));
                    }
                }

                var backupCreated = false;
                if (pending.Count > 0)
                {
                    backupCreated = EnsureBackup(items);
                    if (!MoveBatches(folderView, pending))
                    {
                        return new DesktopIconTidyResult(false, items.Count, 0, items.Count, backupCreated, "the desktop view refused to move the icons");
                    }

                    var offGrid = WaitForOffGrid(folderView, pending);
                    if (offGrid > 0)
                    {
                        return new DesktopIconTidyResult(
                            false,
                            items.Count,
                            items.Count - offGrid,
                            offGrid,
                            backupCreated,
                            $"{offGrid} icon(s) did not stay on their planned cell");
                    }
                }

                return new DesktopIconTidyResult(true, items.Count, items.Count, 0, backupCreated, null);
            }
            catch (Exception ex)
            {
                Log.Warn("Could not tidy the desktop icons", ex);
                return new DesktopIconTidyResult(false, items?.Count ?? 0, 0, items?.Count ?? 0, false, ex.Message);
            }
            finally
            {
                FreeItems(items);
                Release(view);
            }
        }
    }

    /// <summary>
    /// Moves every icon that has an entry in the one-time backup back to its recorded position
    /// (clamped to the current work area in case the resolution shrank). Never throws.
    /// </summary>
    public DesktopIconRestoreResult Restore()
    {
        lock (_gate)
        {
            IShellView? view = null;
            List<DesktopItem>? items = null;
            try
            {
                var backup = LoadBackup();
                if (backup is null || backup.Items.Count == 0)
                {
                    return new DesktopIconRestoreResult(false, 0, 0, "no icon layout backup was found");
                }

                if (!ShellMenuNative.TryGetDesktopShellView(out view) || view is null)
                {
                    return new DesktopIconRestoreResult(false, 0, 0, "the desktop view is not available");
                }

                if (view is not IFolderView folderView)
                {
                    return new DesktopIconRestoreResult(false, 0, 0, "the desktop view does not expose its item view");
                }

                items = ReadItems(folderView);
                var byId = new Dictionary<string, IconBackupEntry>(StringComparer.OrdinalIgnoreCase);
                var byName = new Dictionary<string, IconBackupEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in backup.Items)
                {
                    if (entry.Id.Length > 0)
                    {
                        byId.TryAdd(entry.Id, entry);
                    }

                    if (entry.Name.Length > 0)
                    {
                        byName.TryAdd(entry.Name, entry);
                    }
                }

                var work = NativeMethods.GetPrimaryMonitorWorkArea();
                var pending = new List<MoveRequest>();
                var matched = 0;
                foreach (var item in items)
                {
                    IconBackupEntry? entry = null;
                    if (item.Id.Length > 0)
                    {
                        byId.TryGetValue(item.Id, out entry);
                    }

                    if (entry is null && item.Name.Length > 0)
                    {
                        byName.TryGetValue(item.Name, out entry);
                    }

                    if (entry is null)
                    {
                        continue;
                    }

                    matched++;
                    var x = Math.Clamp(entry.X, work.Left, Math.Max(work.Left, work.Right - 1));
                    var y = Math.Clamp(entry.Y, work.Top, Math.Max(work.Top, work.Bottom - 1));
                    if (item.X != x || item.Y != y)
                    {
                        pending.Add(new MoveRequest(item, new IconCell(x, y)));
                    }
                }

                if (matched == 0)
                {
                    return new DesktopIconRestoreResult(false, items.Count, 0, "none of the backed-up icons are on the desktop");
                }

                if (pending.Count > 0)
                {
                    if (!MoveBatches(folderView, pending))
                    {
                        return new DesktopIconRestoreResult(false, items.Count, 0, "the desktop view refused to move the icons");
                    }

                    var offTarget = WaitForOffGrid(folderView, pending);
                    if (offTarget > 0)
                    {
                        return new DesktopIconRestoreResult(false, items.Count, matched - offTarget, $"{offTarget} icon(s) did not return to their saved position");
                    }
                }

                return new DesktopIconRestoreResult(true, items.Count, matched, null);
            }
            catch (Exception ex)
            {
                Log.Warn("Could not restore the desktop icon layout", ex);
                return new DesktopIconRestoreResult(false, items?.Count ?? 0, 0, ex.Message);
            }
            finally
            {
                FreeItems(items);
                Release(view);
            }
        }
    }

    /// <summary>
    /// Reads the live desktop items, their grid spacing and the work area without moving or
    /// touching anything. Returns null when Explorer's desktop view is unavailable.
    /// </summary>
    public DesktopIconViewSnapshot? ReadSnapshot()
    {
        lock (_gate)
        {
            IShellView? view = null;
            List<DesktopItem>? items = null;
            try
            {
                if (!ShellMenuNative.TryGetDesktopShellView(out view) || view is null)
                {
                    return null;
                }

                if (view is not IFolderView folderView)
                {
                    return null;
                }

                var spacing = ReadSpacing(folderView, view);
                items = ReadItems(folderView);
                var workRect = NativeMethods.GetPrimaryMonitorWorkArea();
                var work = new GridRect(workRect.Left, workRect.Top, workRect.Right, workRect.Bottom);
                var (anchorX, anchorY) = DesktopIconLayout.ResolveAnchor(
                    work,
                    spacing.X,
                    spacing.Y,
                    items.Count > 0 ? items.Min(i => i.X) : null,
                    items.Count > 0 ? items.Min(i => i.Y) : null);
                var snapshotItems = items
                    .Select(i => new DesktopIconInfo(i.Id, i.Name, i.X, i.Y))
                    .ToList();
                return new DesktopIconViewSnapshot(snapshotItems, spacing.X, spacing.Y, anchorX, anchorY, work);
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read the desktop icon layout", ex);
                return null;
            }
            finally
            {
                FreeItems(items);
                Release(view);
            }
        }
    }

    /// <summary>
    /// Moves one icon to a physical pixel position on the shell grid (used after a desktop drag).
    /// Other icons keep their places; the shell snaps the target position and the move is verified.
    /// </summary>
    public bool MoveIcon(string id, int x, int y)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        lock (_gate)
        {
            IShellView? view = null;
            List<DesktopItem>? items = null;
            try
            {
                if (!ShellMenuNative.TryGetDesktopShellView(out view)
                    || view is null
                    || view is not IFolderView folderView)
                {
                    return false;
                }

                items = ReadItems(folderView);
                var item = items.FirstOrDefault(i => i.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                    ?? items.FirstOrDefault(i => i.Name.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (item is null)
                {
                    return false;
                }

                if (item.X == x && item.Y == y)
                {
                    return true;
                }

                var move = new MoveRequest(item, new IconCell(x, y));
                if (!MoveBatches(folderView, [move]))
                {
                    return false;
                }

                return WaitForOffGrid(folderView, [move]) == 0;
            }
            catch (Exception ex)
            {
                Log.Warn("Could not move a desktop icon", ex);
                return false;
            }
            finally
            {
                FreeItems(items);
                Release(view);
            }
        }
    }

    private static DesktopIconTidyResult Failed(string error)
        => new(false, 0, 0, 0, false, error);

    private static POINT ReadSpacing(IFolderView view, IShellView shellView)
    {
        if (view.GetSpacing(out var spacing) >= 0 && spacing.X > 0 && spacing.Y > 0)
        {
            return spacing;
        }

        var hwnd = nint.Zero;
        try
        {
            shellView.GetWindow(out hwnd);
        }
        catch (Exception)
        {
        }

        var dpi = hwnd != nint.Zero ? NativeMethods.GetDpiForWindow(hwnd) : 0;
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        return new POINT
        {
            X = Math.Max(1, (int)Math.Round(FallbackSpacingDipX * scale)),
            Y = Math.Max(1, (int)Math.Round(FallbackSpacingDipY * scale)),
        };
    }

    private static List<DesktopItem> ReadItems(IFolderView view)
    {
        var items = new List<DesktopItem>();
        var enumIid = typeof(IEnumIDList).GUID;
        var hr = view.Items(DesktopIconNative.SvgioAllView, ref enumIid, out var enumObject);
        if (hr < 0 || enumObject is not IEnumIDList list)
        {
            Release(enumObject);
            throw new InvalidOperationException($"The desktop view did not return its item list (0x{hr:X8}).");
        }

        try
        {
            while (true)
            {
                var next = list.Next(1, out var pidl, out var fetched);
                if (next != 0 || fetched == 0 || pidl == nint.Zero)
                {
                    break;
                }

                try
                {
                    var clone = DesktopIconNative.ILClone(pidl);
                    if (clone == nint.Zero)
                    {
                        continue;
                    }

                    if (view.GetItemPosition(clone, out var position) < 0)
                    {
                        DesktopIconNative.ILFree(clone);
                        continue;
                    }

                    var id = GetName(clone, DesktopIconNative.SigdnDesktopAbsoluteParsing)
                        ?? GetName(clone, DesktopIconNative.SigdnNormalDisplay)
                        ?? "";
                    var name = GetName(clone, DesktopIconNative.SigdnNormalDisplay) ?? "";
                    items.Add(new DesktopItem
                    {
                        Pidl = clone,
                        Id = id,
                        Name = name,
                        X = position.X,
                        Y = position.Y,
                    });
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pidl);
                }
            }
        }
        finally
        {
            Release(enumObject);
        }

        return items;
    }

    private static string? GetName(nint pidl, uint sigdn)
    {
        try
        {
            return DesktopIconNative.SHGetNameFromIDList(pidl, sigdn, out var name) >= 0 ? name : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool MoveBatches(IFolderView view, List<MoveRequest> moves)
    {
        for (var start = 0; start < moves.Count; start += BatchSize)
        {
            var count = Math.Min(BatchSize, moves.Count - start);
            var pidls = new nint[count];
            var points = new POINT[count];
            for (var i = 0; i < count; i++)
            {
                var move = moves[start + i];
                pidls[i] = move.Item.Pidl;
                points[i] = new POINT { X = move.Target.X, Y = move.Target.Y };
            }

            var hr = view.SelectAndPositionItems((uint)count, pidls, points, DesktopIconNative.SvsiPositionItem);
            if (hr < 0)
            {
                Log.Warn($"The desktop view refused a batch of icon moves (0x{hr:X8}).");
                return false;
            }
        }

        return true;
    }

    private static int WaitForOffGrid(IFolderView view, List<MoveRequest> moves)
    {
        var offGrid = 0;
        for (var attempt = 0; attempt < VerifyAttempts; attempt++)
        {
            offGrid = 0;
            foreach (var move in moves)
            {
                if (view.GetItemPosition(move.Item.Pidl, out var position) < 0
                    || position.X != move.Target.X
                    || position.Y != move.Target.Y)
                {
                    offGrid++;
                }
            }

            if (offGrid == 0)
            {
                return 0;
            }

            Thread.Sleep(VerifyDelayMs);
        }

        return offGrid;
    }

    private bool EnsureBackup(IReadOnlyList<DesktopItem> items)
    {
        var existing = LoadBackup();
        if (existing is not null)
        {
            return false;
        }

        if (File.Exists(_backupPath) || File.Exists(_backupPath + ".tmp"))
        {
            // Never overwrite a corrupt backup with positions Harbor may already have arranged:
            // keep the damaged file for inspection and leave the desktop untouched.
            PreserveInvalidBackup();
            throw new InvalidOperationException("the existing desktop icon backup is unreadable, so the icons were left untouched");
        }

        var backup = new IconBackup
        {
            CapturedAt = DateTimeOffset.Now,
            Items = items
                .Select(i => new IconBackupEntry { Id = i.Id, Name = i.Name, X = i.X, Y = i.Y })
                .ToList(),
        };
        SaveBackup(backup);
        return true;
    }

    private IconBackup? LoadBackup()
    {
        var main = TryLoadBackup(_backupPath);
        if (main is not null)
        {
            TryDeleteFile(_backupPath + ".tmp");
            return main;
        }

        var tempPath = _backupPath + ".tmp";
        var temp = TryLoadBackup(tempPath);
        if (temp is null)
        {
            return null;
        }

        if (File.Exists(_backupPath) && !ArchiveInvalidBackup())
        {
            Log.Warn("Could not archive the unreadable desktop icon backup; keeping the valid temporary file for recovery.");
            return temp;
        }

        try
        {
            File.Move(tempPath, _backupPath, overwrite: true);
            Log.Info("Recovered the desktop icon backup from its temporary file.");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not promote the recovered desktop icon backup", ex);
        }

        return temp;
    }

    private static IconBackup? TryLoadBackup(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var backup = JsonSerializer.Deserialize<IconBackup>(File.ReadAllText(path), JsonOptions);
            if (backup?.Items is null || backup.Items.Count == 0)
            {
                return null;
            }

            foreach (var entry in backup.Items)
            {
                if (entry is null
                    || (string.IsNullOrEmpty(entry.Id) && string.IsNullOrEmpty(entry.Name))
                    || entry.X < -100000 || entry.X > 100000
                    || entry.Y < -100000 || entry.Y > 100000)
                {
                    return null;
                }
            }

            return backup;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read the desktop icon backup {Path.GetFileName(path)}", ex);
            return null;
        }
    }

    private void SaveBackup(IconBackup backup)
    {
        // Flushed atomic swap so a crash while saving cannot leave a truncated icon-layout backup.
        AtomicFile.WriteAllText(_backupPath, JsonSerializer.Serialize(backup, JsonOptions));
    }

    private bool ArchiveInvalidBackup()
    {
        try
        {
            if (!File.Exists(_backupPath))
            {
                return true;
            }

            var corruptPath = BackupArchive.CorruptPath(_backupPath, DateTimeOffset.UtcNow);
            File.Move(_backupPath, corruptPath, overwrite: false);
            Log.Warn($"Preserved an unreadable desktop icon backup as {Path.GetFileName(corruptPath)}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not preserve the unreadable desktop icon backup", ex);
            return false;
        }
    }

    private void PreserveInvalidBackup()
    {
        if (ArchiveInvalidBackup())
        {
            TryDeleteFile(_backupPath + ".tmp");
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not remove {Path.GetFileName(path)}", ex);
        }
    }

    private static void FreeItems(List<DesktopItem>? items)
    {
        if (items is null)
        {
            return;
        }

        foreach (var item in items)
        {
            if (item.Pidl != nint.Zero)
            {
                DesktopIconNative.ILFree(item.Pidl);
                item.Pidl = nint.Zero;
            }
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is null)
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }
        catch (Exception)
        {
        }
    }

    private readonly record struct MoveRequest(DesktopItem Item, IconCell Target);

    private sealed class DesktopItem
    {
        public nint Pidl { get; set; }
        public string Id { get; init; } = "";
        public string Name { get; init; } = "";
        public int X { get; init; }
        public int Y { get; init; }
    }

    private sealed class IconBackup
    {
        public DateTimeOffset CapturedAt { get; set; }
        public List<IconBackupEntry> Items { get; set; } = [];
    }

    private sealed class IconBackupEntry
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int X { get; set; }
        public int Y { get; set; }
    }
}
