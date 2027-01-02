using Balance.Configuration.Helpers;

namespace Balance.Data.Helpers;

public static class DbPathHelper
{
    public static string GetDbPath()
    {
        var root = RuntimeEnvironment.IsContainer
            ? "/data"
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "balance-budget"
            );

        var path = Path.Join(root, "balance.db");

        try
        {
            // Ensure that the data directory exists
            if (!Directory.Exists(root))
                Directory.CreateDirectory(root);

            // Ensure we can write to it
            var probe = Path.Join(root, $".probe-{Guid.NewGuid():N}");
            using var _ = File.Create(probe, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new InvalidOperationException(
                $"Balance can not be started. The database path '{path}' is not writeable. "
                    + "Please ensure that the configured user/group has write permissions.",
                ex
            );
        }

        return path;
    }
}
