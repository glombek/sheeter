namespace Sheeter.Core.Actions;

/// <summary>
/// Whether an action runs once per surviving row, or once against the whole result set.
/// </summary>
public enum ActionScope
{
    PerRow,
    Batch,
}
