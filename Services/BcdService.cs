using System;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;

namespace DUMB.Services;

/// <summary>
/// Service for managing Windows Boot Configuration Data (BCD)
/// </summary>
public class BcdService
{
    private readonly string _bcdEditPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.System),
        "bcdedit.exe"
    );

    /// <summary>
    /// Creates a backup of the BCD store
    /// </summary>
    public async Task<bool> BackupBcdAsync(string backupPath)
    {
        try
        {
            var processInfo = new ProcessStartInfo
            {
                FileName = _bcdEditPath,
                Arguments = $"/export \"{backupPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = "runas" // Run as administrator
            };

            using var process = Process.Start(processInfo);
            if (process == null)
                return false;

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error backing up BCD: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Restores a BCD store from a backup
    /// </summary>
    public async Task<bool> RestoreBcdAsync(string backupPath)
    {
        try
        {
            if (!File.Exists(backupPath))
                return false;

            var processInfo = new ProcessStartInfo
            {
                FileName = _bcdEditPath,
                Arguments = $"/import \"{backupPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = "runas"
            };

            using var process = Process.Start(processInfo);
            if (process == null)
                return false;

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error restoring BCD: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Creates a new BCD store at the specified path
    /// </summary>
    public async Task<bool> CreateBcdAsync(string bcdPath)
    {
        try
        {
            var processInfo = new ProcessStartInfo
            {
                FileName = _bcdEditPath,
                Arguments = $"/store \"{bcdPath}\" /create",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = "runas"
            };

            using var process = Process.Start(processInfo);
            if (process == null)
                return false;

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error creating BCD: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Opens an existing BCD store
    /// </summary>
    public async Task<string?> ReadBcdAsync(string bcdPath)
    {
        try
        {
            if (!File.Exists(bcdPath))
                return null;

            var processInfo = new ProcessStartInfo
            {
                FileName = _bcdEditPath,
                Arguments = $"/store \"{bcdPath}\" /enum all",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = "runas"
            };

            using var process = Process.Start(processInfo);
            if (process == null)
                return null;

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();

            return process.ExitCode == 0 ? output : null;
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error reading BCD: {ex.Message}");
            return null;
        }
    }
}