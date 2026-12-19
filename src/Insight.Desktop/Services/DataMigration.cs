using System.IO;

namespace Insight.Desktop.Services;

/// <summary>
/// Переносит данные при смене каталога хранения. Существующие файлы в новом каталоге не перезаписываются.
/// </summary>
public static class DataMigration
{
    public static void MoveData(string oldDirectory, string newDirectory)
    {
        var oldFull = Path.GetFullPath(oldDirectory);
        var newFull = Path.GetFullPath(newDirectory);

        Directory.CreateDirectory(newFull);
        if (string.Equals(oldFull.TrimEnd(Path.DirectorySeparatorChar), newFull.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return;
        if (!Directory.Exists(oldFull))
            return;

        MoveDirectoryContents(oldFull, newFull);
    }

    private static void MoveDirectoryContents(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var targetFile = Path.Combine(targetDir, Path.GetFileName(file));
            if (!File.Exists(targetFile))
                File.Move(file, targetFile);
        }

        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            var targetSubDir = Path.Combine(targetDir, Path.GetFileName(dir));
            if (!Directory.Exists(targetSubDir))
            {
                Directory.Move(dir, targetSubDir);
            }
            else
            {
                MoveDirectoryContents(dir, targetSubDir);
                TryDeleteEmptyDirectory(dir);
            }
        }
    }

    private static void TryDeleteEmptyDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch
        {
            // не критично
        }
    }
}
