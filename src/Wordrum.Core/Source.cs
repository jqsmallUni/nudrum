namespace Wordrum.Core;

/// <summary>
/// Who produced a piece of data. Re-running an analysis replaces only <see cref="Auto"/> items.
/// <see cref="Manual"/> is the default so that data of unknown origin is never overwritten.
/// </summary>
public enum Source
{
    Manual,
    Auto
}
