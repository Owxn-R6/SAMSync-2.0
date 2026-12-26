namespace Sync.ServiceMonitor;

public interface IFolderProbe
{
    IReadOnlyList<FolderStatusPayload> Probe(IReadOnlyList<FolderWatchOptions> folders, DateTimeOffset now);
}

public sealed class FolderQueueProbe : IFolderProbe
{
    public IReadOnlyList<FolderStatusPayload> Probe(IReadOnlyList<FolderWatchOptions> folders, DateTimeOffset now)
    {
        if (folders.Count == 0) return [];

        var results = new List<FolderStatusPayload>(folders.Count);
        foreach (var folder in folders)
        {
            var path = folder.Path?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(path)) continue;

            if (!Directory.Exists(path))
            {
                results.Add(new FolderStatusPayload(path, 0, null, folder.IsErrorFolder, "Red"));
                continue;
            }

            try
            {
                var count = 0;
                DateTime? oldestUtc = null;
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly))
                {
                    count++;
                    try
                    {
                        var mtime = File.GetLastWriteTimeUtc(file);
                        if (oldestUtc is null || mtime < oldestUtc.Value) oldestUtc = mtime;
                    }
                    catch (FileNotFoundException)
                    {
                        // File was processed/moved while scanning.
                    }
                }

                int? oldestAgeMinutes = oldestUtc is DateTime dt
                    ? (int)Math.Max(0, Math.Floor((now.UtcDateTime - dt).TotalMinutes))
                    : null;

                var status = ComputeStatus(folder.IsErrorFolder, count, oldestAgeMinutes);
                results.Add(new FolderStatusPayload(path, count, oldestAgeMinutes, folder.IsErrorFolder, status));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                results.Add(new FolderStatusPayload(path, 0, null, folder.IsErrorFolder, "Red"));
            }
        }

        return results;
    }

    private static string ComputeStatus(bool isErrorFolder, int count, int? oldestAgeMinutes)
    {
        if (isErrorFolder)
        {
            return count >= 100 ? "Red" : count >= 10 ? "Amber" : "Green";
        }

        var age = oldestAgeMinutes ?? 0;
        if (age >= 240 || count >= 2000) return "Red";
        if (age >= 60 || count >= 500) return "Amber";
        return "Green";
    }
}
