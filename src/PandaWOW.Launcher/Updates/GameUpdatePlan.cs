using PandaWOW.Launcher.Networking;

namespace PandaWOW.Launcher.Updates;

public enum FileUpdateReason
{
    Missing,
    SizeMismatch,
    HashMismatch
}

public sealed record FileUpdateItem(PatchFileDto File, FileUpdateReason Reason);

public sealed record GameUpdatePlan(
    IReadOnlyList<FileUpdateItem> Downloads,
    IReadOnlyList<string> FilesToDelete)
{
    public long DownloadBytes => Downloads.Sum(item => Math.Max(0, item.File.Size));
}
