using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Pages;

public sealed class DuelLogBuffer
{
    private readonly List<DuelLogEntry> _entries = [];
    public IReadOnlyList<DuelLogEntry> Entries => _entries;
    public long Through { get; private set; }
    public int Cursor => _entries.Count;
    public bool HasGap => Through > Cursor;

    public void Observe(long through, DuelLogEntry[] entries)
    {
        Through = Math.Max(Through, through);
        foreach (var entry in entries)
        {
            if (entry.Number <= Cursor) continue;
            if (entry.Number != Cursor + 1L) return;
            _entries.Add(entry);
        }
    }
}
