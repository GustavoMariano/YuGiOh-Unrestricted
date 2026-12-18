using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Pages;

public sealed class DuelProjectionCursor(string code)
{
    public long Revision { get; private set; } = -1;

    public bool Accept(DuelView view, long generation, bool resync = false)
    {
        if (view.Code != code || view.Generation != generation || view.Revision < Revision || (!resync && view.Revision == Revision))
            return false;
        Revision = view.Revision;
        return true;
    }
}
