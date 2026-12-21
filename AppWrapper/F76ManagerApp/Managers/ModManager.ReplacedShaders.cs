namespace F76ManagerApp.Managers;

// Version 1.1.5 could copy a creation over the game's shader archive. That is gone, so the original goes back.
public partial class ModManager
{
    private const string GameShaderArchive = "SeventySix - Shaders.ba2";
    private const string ShaderCreationTag = "f76manager:stealth-shader";

    private void RestoreReplacedShaders()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(AppPaths.DataPath)) return;
            var metadata = LoadMetadata();
            var tagged = metadata.Where(kv => kv.Value?.Details?.Contains(ShaderCreationTag, StringComparison.OrdinalIgnoreCase) == true).ToList();
            if (tagged.Count == 0) return;

            string live = Path.Combine(AppPaths.DataPath, GameShaderArchive);
            if (tagged.Any(kv => ResolveCreationBundlePath(kv.Key) is { } creation && HasSameContent(creation, live)))
            {
                string backup = GetVanillaBackupFilePath(GameShaderArchive);
                if (File.Exists(backup))
                {
                    // Copied beside it first, so a full disk or a locked file never leaves the game's file half written.
                    string temp = live + ".f76m-tmp";
                    try
                    {
                        File.Copy(backup, temp, overwrite: true);
                        File.Move(temp, live, overwrite: true);
                    }
                    finally
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                    _logger($"[VANILLA] Restored game file '{GameShaderArchive}' from backup.");
                }
                else
                {
                    ReportStatus("warning", $"'{GameShaderArchive}' was changed by an older version. Verify game files in Steam to restore it.");
                }
            }

            foreach (var (_, meta) in tagged)
                meta.Details = meta.Details!.Replace(ShaderCreationTag, "", StringComparison.OrdinalIgnoreCase).Trim();
            SaveMetadata(metadata);
        }
        catch (Exception ex)
        {
            _logger($"[VANILLA] Could not restore '{GameShaderArchive}': {ex.Message}");
        }
    }
}
