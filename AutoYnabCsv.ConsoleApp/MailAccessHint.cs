namespace AutoYnabCsv.App;

/// <summary>
/// The one thing to say when mail cannot be read and the command needs it. A conversion without
/// mail has no hints and no evidence, so the command stops instead of handing over rows that look
/// complete but are not.
/// </summary>
internal static class MailAccessHint
{
    public const string Unreadable =
        "Cannot read ~/Library/Mail — Full Disk Access is missing.\n"
        + "  Grant it to Terminal (or VS Code) in System Settings → Privacy & Security → Full Disk Access,\n"
        + "  quit and reopen that app, then rerun. From an editor terminal: ./scripts/mail-sync.sh --via-terminal\n"
        + "  Do not proceed without mail; pass --no-index only to use the existing index without syncing.";
}
