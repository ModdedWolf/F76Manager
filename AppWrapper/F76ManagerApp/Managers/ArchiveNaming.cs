using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace F76ManagerApp.Managers;

/// <summary>
/// The game only loads archives listed in Custom.ini by a plain ASCII file name. Archives with any other
/// name are stored under a safe file name while the typed name is kept as the mod's display name.
/// </summary>
public static class ArchiveNaming
{
    private static readonly Regex SuffixPattern = new(@"^(?<stem>.*?)(?<suffix> - [A-Za-z0-9_ ]+)$", RegexOptions.Compiled);

    public static bool IsArchive(string? path) =>
        (path ?? "").Trim().EndsWith(".ba2", StringComparison.OrdinalIgnoreCase);

    public static bool IsSafe(string? name) =>
        (name ?? "").All(c => c >= 0x20 && c < 0x7F);

    /// <summary>
    /// Returns the name unchanged when the game can load it. Otherwise returns a stable ASCII name; the same
    /// input always gives the same result, and " - Textures" style endings are kept so paired archives still match.
    /// </summary>
    public static string ToSafeBaseName(string? baseName)
    {
        string name = (baseName ?? "").Trim();
        if (IsSafe(name)) return name;

        string suffix = "";
        var match = SuffixPattern.Match(name);
        if (match.Success && !IsSafe(match.Groups["stem"].Value))
        {
            name = match.Groups["stem"].Value;
            suffix = match.Groups["suffix"].Value;
        }

        var readable = new StringBuilder();
        foreach (char c in name.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            readable.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '(' or ')' ? c : ' ');
        }
        string prefix = Regex.Replace(readable.ToString(), @"\s+", " ").Trim(' ', '_', '-', '.');
        if (!prefix.Any(char.IsAsciiLetterOrDigit)) prefix = "Mod";
        if (prefix.Length > 60) prefix = prefix.Substring(0, 60).TrimEnd();

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(name.Normalize(NormalizationForm.FormC).ToLowerInvariant()));
        return $"{prefix}_{Convert.ToHexString(hash, 0, 4)}{suffix}";
    }

    public static string ToSafeFileName(string fileName) =>
        IsArchive(fileName) && !IsSafe(fileName)
            ? ToSafeBaseName(Path.GetFileNameWithoutExtension(fileName)) + ".ba2"
            : fileName;
}
