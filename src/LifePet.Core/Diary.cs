namespace LifePet.Core;

/// <summary>
/// One entry in the pet's companion diary/story file. Language-neutral:
/// title/text are localization keys with named parameters; the app renders
/// them in the selected language (fa/en/...) before writing the diary file.
/// </summary>
public sealed record DiaryEntry(
    DateTimeOffset Timestamp,
    string TitleKey,
    string TextKey,
    IReadOnlyDictionary<string, string> Args);

/// <summary>Appends pre-rendered markdown to LifePet-Diary.md next to the
/// state file. Rendering/localization is the app's job.</summary>
public static class DiaryWriter
{
    public static void Append(string diaryPath, string markdownEntry, string headerIfNew)
    {
        var dir = Path.GetDirectoryName(diaryPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        if (!File.Exists(diaryPath))
            File.WriteAllText(diaryPath, headerIfNew);
        File.AppendAllText(diaryPath, markdownEntry);
    }
}
