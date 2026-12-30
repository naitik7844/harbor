using System.IO;
using System.Text;

namespace Harbor.App.Services;

/// <summary>
/// Writes a small UTF-8 file through a flushed temporary sibling and an atomic move, so a crash
/// or power loss cannot leave a truncated state file behind.
/// </summary>
internal static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var tempPath = path + ".tmp";
        try
        {
            using (var stream = new FileStream(
                tempPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            // A failed write is not a crash: remove the partial temp file. A power loss cannot run
            // this cleanup, which is why loaders also look for a valid .tmp sibling.
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception)
            {
            }

            throw;
        }
    }
}
