using Harbor.Core;

namespace Harbor.Core.Tests;

public sealed class DockOrderTests
{
    private static PinnedApp Pin(string name) => new()
    {
        Id = "pin:" + name,
        Name = name,
        TargetPath = $@"C:\Apps\{name}.exe",
    };

    [Fact]
    public void ApplyVisibleOrder_ReordersVisiblePinsExactly()
    {
        var a = Pin("A");
        var b = Pin("B");
        var c = Pin("C");
        var existing = new[] { a, b, c };

        var result = DockOrder.ApplyVisibleOrder(existing, [c, a, b]);

        Assert.Equal(["C", "A", "B"], result.Select(p => p.Name));
    }

    [Fact]
    public void ApplyVisibleOrder_KeepsHiddenPinsAfterVisibleInOriginalOrder()
    {
        var a = Pin("A");
        var b = Pin("B");
        var c = Pin("C");
        var hidden1 = Pin("Hidden1");
        var hidden2 = Pin("Hidden2");
        var existing = new[] { a, hidden1, b, hidden2, c };

        var result = DockOrder.ApplyVisibleOrder(existing, [c, a, b]);

        Assert.Equal(["C", "A", "B", "Hidden1", "Hidden2"], result.Select(p => p.Name));
    }

    [Fact]
    public void ApplyVisibleOrder_NewlyAddedPinLandsAtRequestedPosition()
    {
        var a = Pin("A");
        var b = Pin("B");
        var newPin = Pin("New");
        var existing = new[] { a, b };

        var result = DockOrder.ApplyVisibleOrder(existing, [a, newPin, b]);

        Assert.Equal(["A", "New", "B"], result.Select(p => p.Name));
    }

    [Fact]
    public void ApplyVisibleOrder_IgnoresDuplicatesInVisibleList()
    {
        var a = Pin("A");
        var b = Pin("B");
        var existing = new[] { a, b };

        var result = DockOrder.ApplyVisibleOrder(existing, [b, b, a]);

        Assert.Equal(["B", "A"], result.Select(p => p.Name));
    }

    [Fact]
    public void ApplyVisibleOrder_UnchangedOrderProducesSameSequence()
    {
        var a = Pin("A");
        var b = Pin("B");
        var existing = new[] { a, b };

        var result = DockOrder.ApplyVisibleOrder(existing, [a, b]);

        Assert.Equal(existing, result);
    }
}
