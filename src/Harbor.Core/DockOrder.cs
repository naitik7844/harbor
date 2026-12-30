namespace Harbor.Core;

/// <summary>
/// Pure ordering helpers for the pinned apps shown in the Dock. Dragging icons re-orders the
/// visible pins; pins that are currently hidden from the Dock keep their relative order after
/// the visible ones so no configuration is lost.
/// </summary>
public static class DockOrder
{
    /// <summary>
    /// Returns <paramref name="existing"/> with the pins in <paramref name="orderedVisible"/> moved
    /// to the front in that exact order. Pins in <paramref name="existing"/> but not present in
    /// <paramref name="orderedVisible"/> follow afterwards in their original order. Duplicate
    /// entries in <paramref name="orderedVisible"/> are ignored.
    /// </summary>
    public static List<PinnedApp> ApplyVisibleOrder(
        IReadOnlyList<PinnedApp> existing,
        IReadOnlyList<PinnedApp> orderedVisible)
    {
        var result = new List<PinnedApp>(orderedVisible.Count + existing.Count);
        var placed = new HashSet<PinnedApp>();

        foreach (var pin in orderedVisible)
        {
            if (pin is not null && placed.Add(pin))
            {
                result.Add(pin);
            }
        }

        foreach (var pin in existing)
        {
            if (pin is not null && placed.Add(pin))
            {
                result.Add(pin);
            }
        }

        return result;
    }
}
