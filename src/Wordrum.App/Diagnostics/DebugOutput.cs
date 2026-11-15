namespace Wordrum.App;

public static class DebugOutput
{
	private const int MaximumEntries = 1000;
	private static readonly object sync = new();
	private static readonly List<string> entries = new();

	public static event EventHandler? Changed;

	public static IReadOnlyList<string> Entries
	{
		get
		{
			lock (sync)
				return entries.ToArray();
		}
	}

	public static void WriteLine(object? value)
	{
		lock (sync)
		{
			entries.Add($"[{DateTime.Now:HH:mm:ss.fff}] {value}");
			if (entries.Count > MaximumEntries)
				entries.RemoveAt(0);
		}

		Changed?.Invoke(null, EventArgs.Empty);
	}

	public static void Clear()
	{
		lock (sync)
			entries.Clear();

		Changed?.Invoke(null, EventArgs.Empty);
	}
}