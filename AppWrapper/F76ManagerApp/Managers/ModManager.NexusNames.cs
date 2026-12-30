namespace F76ManagerApp.Managers;

public partial class ModManager
{
    public bool UseNexusPageNames { get; set; } = true;

    public void ApplyNexusNameSetting()
    {
        foreach (string path in new[] { AppPaths.LiveModsMetadataFile, AppPaths.PtsModsMetadataFile })
        {
            if (!File.Exists(path)) continue;
            var metadata = LoadMetadataFrom(path);
            bool changed = false;
            foreach (var (key, meta) in metadata)
            {
                if (meta?.NexusModId is not > 0 || !ArchiveNaming.IsArchive(key)) continue;
                changed |= UseNexusPageNames ? ShowPageName(key, meta) : ShowFileName(key, meta);
            }
            if (changed) SaveMetadataTo(path, metadata);
        }
        InvalidateModsListCache();
    }

    private static bool ShowPageName(string key, ModMetadata meta)
    {
        if (string.IsNullOrWhiteSpace(meta.NexusPageName) || meta.Name != Path.GetFileNameWithoutExtension(key)) return false;
        meta.Name = meta.NexusPageName;
        return true;
    }

    private static bool ShowFileName(string key, ModMetadata meta)
    {
        string fileName = Path.GetFileNameWithoutExtension(key);
        if (meta.Name == fileName) return false;
        bool fromNexus = string.IsNullOrWhiteSpace(meta.NexusPageName) ? ArchiveNaming.IsSafe(meta.Name) : meta.Name == meta.NexusPageName;
        if (!fromNexus) return false;
        meta.NexusPageName = meta.Name;
        meta.Name = fileName;
        return true;
    }
}
