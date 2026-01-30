using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using DUMB.Services.Models;

namespace DUMB.Services;

/// <summary>
/// Service for detecting and copying bootloader firmware.
/// </summary>
public sealed class BootloaderService
{
    private const string EfiBootRelativePath = "EFI\\Microsoft\\Boot";
    private const string LegacyBootRelativePath = "Boot";
    private const string EspGptTypeGuid = "{C12A7328-F81F-11D2-BA4B-00A0C93EC93B}";

    /// <summary>Temp folder prefix for mount-to-folder (no drive letter). Created under %TEMP%, removed after use.</summary>
    private static readonly string EspMountFolderRoot = Path.Combine(Path.GetTempPath(), "DUMB_ESP");

    // FirmwareType (Win32_ComputerSystem): 1=Other, 2=Unknown, 3=Legacy BIOS, 4=UEFI

    private static readonly HashSet<string> UefiBootManagerFiles = new(StringComparer.OrdinalIgnoreCase)
        { "bootmgfw.efi", "bootmgr.efi" };
    private static readonly HashSet<string> LegacyBootManagerFiles = new(StringComparer.OrdinalIgnoreCase)
        { "bootmgr", "bootmgr.exe" };
    private static readonly HashSet<string> WindowsLoaderFiles = new(StringComparer.OrdinalIgnoreCase)
        { "winload.efi", "winload.exe" };
    private static readonly HashSet<string> ResumeLoaderFiles = new(StringComparer.OrdinalIgnoreCase)
        { "winresume.efi", "winresume.exe" };
    private static readonly HashSet<string> MemTestFiles = new(StringComparer.OrdinalIgnoreCase)
        { "memtest.efi", "memtest.exe" };

    /// <summary>
    /// Detects the current boot environment (UEFI vs Legacy) and locates bootloader files.
    /// </summary>
    public Task<BootEnvironmentInfo> DetectBootEnvironmentAsync(CancellationToken ct = default) =>
        Task.Run(() => DetectBootEnvironmentCore(ct), ct);

    /// <summary>
    /// Synchronous boot environment detection. Prefer async overload on UI thread.
    /// </summary>
    public BootEnvironmentInfo DetectBootEnvironment()
    {
        return DetectBootEnvironmentCore(CancellationToken.None);
    }

    private static BootEnvironmentInfo DetectBootEnvironmentCore(CancellationToken ct)
    {
        var logger = LoggingService.Instance;
        logger.LogInfo("Starting boot environment detection");

        // Detect firmware type by checking for EFI System Partition
        // (FirmwareType property is not available on all Windows 11 systems)
        logger.LogInfo("Detecting firmware type by checking for EFI System Partition");
        var (efiPath, _, efiFound, _) = FindEfiBootloaderPath();
        
        int rawType;
        if (efiFound)
        {
            logger.LogInfo("EFI System Partition found, detected UEFI firmware");
            rawType = 4; // UEFI
        }
        else
        {
            logger.LogInfo("No EFI System Partition found, assuming Legacy BIOS");
            rawType = 3; // Legacy BIOS
        }

        ct.ThrowIfCancellationRequested();
        var firmwareType = MapFirmwareType(rawType);
        logger.LogInfo($"Mapped firmware type: {firmwareType} (raw={rawType})");

        string? bootPath = null;
        string? bootRoot = null;
        bool found = false;
        string? error = null;

        if (firmwareType == BootFirmwareType.Uefi)
        {
            logger.LogInfo("Detected UEFI firmware, searching for EFI bootloader path");
            (bootPath, bootRoot, found, error) = FindEfiBootloaderPath();
        }
        else if (firmwareType == BootFirmwareType.LegacyBios || firmwareType == BootFirmwareType.Unknown)
        {
            logger.LogInfo("Detected Legacy BIOS or Unknown firmware, searching for legacy bootloader path");
            (bootPath, bootRoot, found, error) = FindLegacyBootloaderPath();
        }

        if (found)
        {
            logger.LogInfo($"Bootloader path found: {bootPath} (root: {bootRoot})");
        }
        else
        {
            logger.LogError($"Bootloader path not found. Error: {error ?? "Unknown error"}");
        }

        return new BootEnvironmentInfo
        {
            RawFirmwareType = rawType,
            FirmwareType = firmwareType,
            BootloaderPath = bootPath,
            BootVolumeRoot = bootRoot,
            BootloaderPathFound = found,
            Error = error
        };
    }

    /// <summary>
    /// Enumerates bootloader files in the given path (or from current boot environment).
    /// Uses direct volume GUID access or mount-to-folder (no drive letter); minimal crumbs.
    /// </summary>
    public Task<IReadOnlyList<BootloaderFileInfo>> EnumerateBootloaderFilesAsync(
        string? bootPath = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var list = new List<BootloaderFileInfo>();

            // Helper to convert a file path to GUID format (converts drive letters to GUID)
            string NormalizeFilePathToGuid(string filePath)
            {
                // Already a GUID path
                if (filePath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                    return filePath;
                
                // Drive letter path - convert to GUID
                if (filePath.Length >= 2 && filePath[1] == ':')
                {
                    var driveRoot = $"{filePath.Substring(0, 2)}\\";
                    try
                    {
                        var sb = new System.Text.StringBuilder(512);
                        if (Native.GetVolumeNameForVolumeMountPointW(driveRoot, sb, (uint)sb.Capacity))
                        {
                            var volumeGuid = sb.ToString().TrimEnd('\\');
                            // Replace drive letter with GUID in the path
                            var relativePath = filePath.Substring(2).TrimStart('\\');
                            return string.IsNullOrEmpty(relativePath) ? volumeGuid + "\\" : Path.Combine(volumeGuid, relativePath);
                        }
                    }
                    catch { }
                }
                
                return filePath; // Return as-is if conversion fails
            }

            IReadOnlyList<BootloaderFileInfo> EnumerateAt(string root)
            {
                var outList = new List<BootloaderFileInfo>();
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                    return outList;
                var isUefi = root.Contains("EFI", StringComparison.OrdinalIgnoreCase);

                void ScanDir(string dir, bool recurse)
                {
                    if (ct.IsCancellationRequested) return;
                    try
                    {
                        foreach (var path in Directory.EnumerateFiles(dir))
                        {
                            if (ct.IsCancellationRequested) return;
                            var name = Path.GetFileName(path);
                            var (category, required) = ClassifyBootloaderFile(name, isUefi);
                            long len = 0;
                            try { len = new FileInfo(path).Length; } catch { }
                            
                            // Normalize path to GUID format (convert drive letters to GUID)
                            var normalizedPath = NormalizeFilePathToGuid(path);
                            
                            // Exclude files under Windows\Boot\DVD (installation media / mounted ISO) so they are never listed
                            if (normalizedPath.IndexOf(@"\DVD\", StringComparison.OrdinalIgnoreCase) >= 0)
                                continue;
                            
                            outList.Add(new BootloaderFileInfo
                            {
                                FullPath = normalizedPath,
                                FileName = name,
                                Length = len,
                                Category = category,
                                IsRequired = required
                            });
                        }
                        if (recurse)
                        {
                            foreach (var sub in Directory.EnumerateDirectories(dir))
                            {
                                if (ct.IsCancellationRequested) return;
                                ScanDir(sub, recurse);
                            }
                        }
                    }
                    catch (Exception) { /* Skip inaccessible dirs */ }
                }

                ScanDir(root, recurse: true);
                return outList;
            }

            var logger = LoggingService.Instance;
            
            // Helper to normalize a path to GUID format (converts drive letters to GUID)
            string? NormalizeToGuidPath(string? path)
            {
                if (string.IsNullOrEmpty(path))
                    return null;
                
                // Already a GUID path
                if (path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                    return path;
                
                // Drive letter path - convert to GUID
                if (path.Length >= 2 && path[1] == ':')
                {
                    var driveRoot = $"{path.Substring(0, 2)}\\";
                    try
                    {
                        var sb = new System.Text.StringBuilder(512);
                        if (Native.GetVolumeNameForVolumeMountPointW(driveRoot, sb, (uint)sb.Capacity))
                        {
                            var volumeGuid = sb.ToString().TrimEnd('\\');
                            // Replace drive letter with GUID in the path
                            var relativePath = path.Substring(2).TrimStart('\\');
                            return string.IsNullOrEmpty(relativePath) ? volumeGuid + "\\" : Path.Combine(volumeGuid, relativePath);
                        }
                    }
                    catch { }
                }
                
                return path; // Return as-is if conversion fails
            }
            
            // Search ALL volumes for BCD files, not just the ESP/system boot path
            logger.LogInfo("Searching all volumes for BCD files");
            
            // Track which volumes we've already searched (by DeviceID/GUID only, no drive letters)
            var searchedVolumes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            
            // First, enumerate the primary boot path if available (normalize to GUID first)
            if (!string.IsNullOrWhiteSpace(bootPath) && Directory.Exists(bootPath))
            {
                var normalizedPath = NormalizeToGuidPath(bootPath);
                logger.LogDebug($"Enumerating bootloader files at provided path: {normalizedPath ?? bootPath}");
                list.AddRange(EnumerateAt(normalizedPath ?? bootPath));
                
                // Track the volume we just searched (extract in same format as EnsureVolumeGuidRoot returns)
                if (!string.IsNullOrEmpty(normalizedPath) && normalizedPath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                {
                    var end = normalizedPath.IndexOf('}', 10);
                    if (end > 10)
                    {
                        // Extract the full volume GUID path (\\?\Volume{guid}\) to match EnsureVolumeGuidRoot format
                        var guidRoot = EnsureVolumeGuidRoot(normalizedPath.Substring(0, end + 1));
                        if (!string.IsNullOrEmpty(guidRoot))
                        {
                            searchedVolumes.Add(guidRoot.TrimEnd('\\'));
                        }
                    }
                }
            }
            else
            {
                var env = DetectBootEnvironmentCore(ct);
                logger.LogDebug($"EnumerateBootloaderFiles: BootloaderPathFound={env.BootloaderPathFound}, BootloaderPath='{env.BootloaderPath ?? "(null)"}'");
                
                if (env.BootloaderPathFound && !string.IsNullOrEmpty(env.BootloaderPath) && Directory.Exists(env.BootloaderPath))
                {
                    var normalizedPath = NormalizeToGuidPath(env.BootloaderPath);
                    logger.LogDebug($"Enumerating bootloader files at detected path: {normalizedPath ?? env.BootloaderPath}");
                    list.AddRange(EnumerateAt(normalizedPath ?? env.BootloaderPath));
                    
                    // Track the volume we just searched (extract in same format as EnsureVolumeGuidRoot returns)
                    if (!string.IsNullOrEmpty(normalizedPath) && normalizedPath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                    {
                        var end = normalizedPath.IndexOf('}', 10);
                        if (end > 10)
                        {
                            // Extract the full volume GUID path (\\?\Volume{guid}\) to match EnsureVolumeGuidRoot format
                            var guidRoot = EnsureVolumeGuidRoot(normalizedPath.Substring(0, end + 1));
                            if (!string.IsNullOrEmpty(guidRoot))
                            {
                                searchedVolumes.Add(guidRoot.TrimEnd('\\'));
                            }
                        }
                    }
                }
                else if (env.BootloaderPathFound)
                {
                    // Path not accessible (null or doesn't exist) - use RunWithEspPath to mount if needed
                    logger.LogInfo("Boot path not accessible, using RunWithEspPath to mount and enumerate");
                    var results = RunWithEspPath(EnumerateAt, ct);
                    list.AddRange(results);
                    
                    // Track volumes from mount-to-folder results (extract in same format as EnsureVolumeGuidRoot returns)
                    foreach (var file in results)
                    {
                        if (file.FullPath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                        {
                            var end = file.FullPath.IndexOf('}', 10);
                            if (end > 10)
                            {
                                // Extract the full volume GUID path (\\?\Volume{guid}\) to match EnsureVolumeGuidRoot format
                                var guidRoot = EnsureVolumeGuidRoot(file.FullPath.Substring(0, end + 1));
                                if (!string.IsNullOrEmpty(guidRoot))
                                {
                                    searchedVolumes.Add(guidRoot.TrimEnd('\\'));
                                }
                            }
                        }
                    }
                }
            }
            
            // Now search ALL volumes for BCD files (using GUID paths only, no drive letters)
            try
            {
                logger.LogDebug("Querying Win32_Volume for all volumes");
                using var vs = new ManagementObjectSearcher("SELECT Label, DeviceID FROM Win32_Volume");
                foreach (ManagementBaseObject v in vs.Get())
                {
                    if (ct.IsCancellationRequested) break;
                    
                    var label = v["Label"]?.ToString() ?? "";
                    var deviceId = v["DeviceID"]?.ToString() ?? "";
                    
                    if (string.IsNullOrEmpty(deviceId))
                        continue;
                    
                    // Always use GUID path, never drive letters
                    var guidRoot = EnsureVolumeGuidRoot(deviceId);
                    if (string.IsNullOrEmpty(guidRoot))
                        continue;
                    
                    // Skip if we already searched this volume (by DeviceID/GUID)
                    var guidKey = guidRoot.TrimEnd('\\');
                    if (searchedVolumes.Contains(guidKey))
                    {
                        logger.LogDebug($"Skipping volume {label} ({deviceId}) - already searched");
                        continue;
                    }
                    
                    // Mark as searched
                    searchedVolumes.Add(guidKey);
                    
                    // Use GUID path for searching
                    var searchRoot = guidRoot;
                    
                    // Search for EFI\Microsoft\Boot\BCD (UEFI) and Boot\BCD (Legacy)
                    var efiBootPath = Path.Combine(searchRoot, "EFI", "Microsoft", "Boot");
                    var legacyBootPath = Path.Combine(searchRoot, "Boot");
                    
                    try
                    {
                        // Try EFI path
                        if (Directory.Exists(efiBootPath))
                        {
                            logger.LogDebug($"Found EFI boot path on volume {label} ({deviceId}), searching for BCD files");
                            list.AddRange(EnumerateAt(efiBootPath));
                        }
                        
                        // Try Legacy path
                        if (Directory.Exists(legacyBootPath))
                        {
                            logger.LogDebug($"Found Legacy boot path on volume {label} ({deviceId}), searching for BCD files");
                            list.AddRange(EnumerateAt(legacyBootPath));
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogDebug($"Error searching volume {label} ({deviceId}): {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning($"Error querying all volumes for BCD files: {ex.Message}");
            }
            
            return (IReadOnlyList<BootloaderFileInfo>)list;
        }, ct);
    }

    /// <summary>
    /// Reads a file from the boot path. Uses direct volume GUID or mount-to-folder (no drive letter).
    /// <paramref name="relativePath"/> is relative to the boot directory (e.g. "BCD", "Fonts/segmono_boot.ttf").
    /// </summary>
    public Task<byte[]?> ReadBootloaderFileAsync(string relativePath, string? bootPath = null, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            byte[]? ReadAt(string root)
            {
                if (string.IsNullOrEmpty(root)) return null;
                var full = Path.Combine(root, relativePath);
                if (!File.Exists(full)) return null;
                try { return File.ReadAllBytes(full); } catch { return null; }
            }
            if (!string.IsNullOrWhiteSpace(bootPath)) { var b = ReadAt(bootPath); if (b != null) return b; }
            var env = DetectBootEnvironmentCore(ct);
            if (env.BootloaderPathFound && !string.IsNullOrEmpty(env.BootloaderPath)) { var b = ReadAt(env.BootloaderPath); if (b != null) return b; }
            return RunWithEspPath(ReadAt, ct);
        }, ct);

    /// <summary>
    /// Writes a file to the boot path. Uses direct volume GUID or mount-to-folder (no drive letter).
    /// <paramref name="relativePath"/> is relative to the boot directory.
    /// </summary>
    public Task<bool> WriteBootloaderFileAsync(string relativePath, byte[] content, string? bootPath = null, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            bool WriteAt(string root)
            {
                if (string.IsNullOrEmpty(root)) return false;
                var full = Path.Combine(root, relativePath);
                try
                {
                    var dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllBytes(full, content);
                    return true;
                }
                catch { return false; }
            }
            if (!string.IsNullOrWhiteSpace(bootPath)) { if (WriteAt(bootPath)) return true; }
            var env = DetectBootEnvironmentCore(ct);
            if (env.BootloaderPathFound && !string.IsNullOrEmpty(env.BootloaderPath)) { if (WriteAt(env.BootloaderPath)) return true; }
            return RunWithEspPath(WriteAt, ct);
        }, ct);

    private static BootFirmwareType MapFirmwareType(int raw)
    {
        // Win32_ComputerSystem.FirmwareType: 1=Other, 2=Unknown, 3=Legacy BIOS, 4=UEFI
        return raw switch
        {
            1 => BootFirmwareType.Other,
            2 => BootFirmwareType.Unknown,
            3 => BootFirmwareType.LegacyBios,
            4 => BootFirmwareType.Uefi,
            _ => BootFirmwareType.Unknown
        };
    }

    /// <summary>Normalize Win32 volume Name to \\?\Volume{GUID}\ form (trailing slash) for path APIs.</summary>
    private static string EnsureVolumeGuidRoot(string name)
    {
        var s = (name ?? "").TrimEnd('\\', '/');
        return s.Length > 0 ? s + "\\" : "";
    }

    /// <summary>
    /// Run an operation with access to the ESP boot path. Prefers direct volume GUID access (no mount, zero crumbs).
    /// If that fails, mounts ESP to a temp folder (no drive letter), runs the callback, then unmounts and deletes the folder.
    /// </summary>
    private static T RunWithEspPath<T>(Func<string, T> usePath, CancellationToken ct = default)
    {
        var logger = LoggingService.Instance;
        var (path, root, found, error) = FindEfiBootloaderPath();
        if (found && !string.IsNullOrEmpty(path) && Directory.Exists(path))
        {
            logger.LogDebug("Using existing ESP path (GUID or drive); no mount.");
            return usePath(path);
        }

        // Resolve ESP and try mount-to-folder
        string? guidRoot = null;
        try
        {
            logger.LogDebug("RunWithEspPath: Resolving ESP volume for mount-to-folder");
            using var vs = new ManagementObjectSearcher("SELECT Label, Name, DriveLetter, DeviceID FROM Win32_Volume");
            foreach (ManagementBaseObject v in vs.Get())
            {
                var label = v["Label"]?.ToString() ?? "";
                if (!string.Equals(label, "ESP", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(label, "EFI System Partition", StringComparison.OrdinalIgnoreCase))
                    continue;
                var name = v["Name"]?.ToString() ?? "";
                var letter = v["DriveLetter"]?.ToString() ?? "";
                var deviceId = v["DeviceID"]?.ToString() ?? "";
                logger.LogDebug($"RunWithEspPath: Found ESP - Label='{label}', DeviceID='{deviceId}', DriveLetter='{letter}', Name='{name}'");

                // Only use drive letter if path actually exists (WMI can report stale drive letter)
                if (!string.IsNullOrEmpty(letter))
                {
                    var p = Path.Combine(letter.TrimEnd('\\'), EfiBootRelativePath);
                    logger.LogDebug($"RunWithEspPath: Checking drive letter path: {p}");
                    if (Directory.Exists(p))
                    {
                        logger.LogInfo($"RunWithEspPath: Using drive letter path: {p}");
                        return usePath(p);
                    }
                    logger.LogDebug($"RunWithEspPath: Drive letter path not accessible (may be stale); using volume GUID.");
                }

                guidRoot = EnsureVolumeGuidRoot(deviceId);
                logger.LogDebug($"RunWithEspPath: Using volume GUID for mount: {guidRoot}");
                break;
            }
        }
        catch (Exception ex)
        {
            logger.LogError("RunWithEspPath: resolve ESP", ex);
        }

        if (string.IsNullOrEmpty(guidRoot))
        {
            logger.LogWarning("RunWithEspPath: no ESP volume found.");
            return usePath("");
        }

        var mountDir = Path.Combine(EspMountFolderRoot, Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(mountDir);
            if (!MountVolumeToFolder(mountDir, guidRoot))
            {
                logger.LogError("RunWithEspPath: mount to folder failed.");
                try { Directory.Delete(mountDir, false); } catch { }
                return usePath("");
            }
            var bootPath = Path.Combine(mountDir, EfiBootRelativePath);
            if (!Directory.Exists(bootPath))
            {
                UnmountFolder(mountDir);
                try { Directory.Delete(mountDir, false); } catch { }
                return usePath("");
            }
            logger.LogDebug("RunWithEspPath: using mount-to-folder (no drive letter); will unmount and delete after use.");
            try
            {
                return usePath(bootPath);
            }
            finally
            {
                UnmountFolder(mountDir);
                try { Directory.Delete(mountDir, recursive: false); } catch { /* best effort */ }
            }
        }
        catch (Exception ex)
        {
            logger.LogError("RunWithEspPath: mount-to-folder", ex);
            try { UnmountFolder(mountDir); } catch { }
            try { if (Directory.Exists(mountDir)) Directory.Delete(mountDir, false); } catch { }
            return usePath("");
        }
    }

    private static bool MountVolumeToFolder(string folderPath, string volumeGuidRoot)
    {
        var mountVol = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "mountvol.exe");
        if (!File.Exists(mountVol)) return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = mountVol,
                Arguments = $"\"{folderPath}\" \"{volumeGuidRoot}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            p?.WaitForExit(10_000);
            return p != null && p.ExitCode == 0;
        }
        catch { return false; }
    }

    private static void UnmountFolder(string folderPath)
    {
        try
        {
            var mountVol = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "mountvol.exe");
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = mountVol,
                Arguments = $"\"{folderPath}\" /D",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            p?.WaitForExit(5_000);
        }
        catch { /* ignore */ }
    }

    private static (string? path, string? root, bool found, string? error) FindEfiBootloaderPath()
    {
        var logger = LoggingService.Instance;
        logger.LogDebug("Searching for EFI System Partition");

        // 1) Try Win32_Volume for ESP - look for exact label "ESP" or "EFI System Partition"
        // Use DeviceID (volume GUID) as canonical; WMI Name/DriveLetter can be stale (e.g. H: removed).
        try
        {
            logger.LogDebug("Querying Win32_Volume for EFI System Partition");
            using var vs = new ManagementObjectSearcher("SELECT Label, Name, DriveLetter, DeviceID FROM Win32_Volume");
            var volumes = vs.Get();
            int volumeCount = 0;
            
            foreach (ManagementBaseObject v in volumes)
            {
                volumeCount++;
                var label = v["Label"]?.ToString() ?? "";
                var name = v["Name"]?.ToString() ?? "";
                var letter = v["DriveLetter"]?.ToString() ?? "";
                var deviceId = v["DeviceID"]?.ToString() ?? "";

                logger.LogDebug($"Volume {volumeCount}: Label='{label}', Name='{name}', DriveLetter='{letter}', DeviceID='{deviceId}'");

                // Check for ESP by label (exact match, not contains)
                bool isEsp = string.Equals(label, "ESP", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(label, "EFI System Partition", StringComparison.OrdinalIgnoreCase);

                if (isEsp)
                {
                    // Use DeviceID as canonical volume root (WMI Name/DriveLetter can be stale)
                    var guidRoot = EnsureVolumeGuidRoot(deviceId);
                    logger.LogInfo($"Found ESP volume by label: Label='{label}', DeviceID='{deviceId}', WMI DriveLetter='{letter}', Name='{name}'");

                    // Only trust drive letter if the boot path actually exists (WMI can report stale H: etc.)
                    if (!string.IsNullOrEmpty(letter))
                    {
                        var root = letter.TrimEnd('\\');
                        var bootPath = Path.Combine(root, EfiBootRelativePath);
                        logger.LogDebug($"ESP reports drive letter, verifying: {bootPath}");
                        if (Directory.Exists(bootPath))
                        {
                            logger.LogInfo($"EFI bootloader path found on mounted ESP: {bootPath}");
                            return (bootPath, root, true, null);
                        }
                        logger.LogDebug($"Drive letter path not accessible (may be stale); using volume GUID {guidRoot}");
                    }

                    // No usable drive letter: use DeviceID (volume GUID) for direct access or mount-to-folder
                    var bootPathGuid = Path.Combine(guidRoot, EfiBootRelativePath);
                    logger.LogDebug($"Using volume GUID path: {bootPathGuid}");
                    try
                    {
                        if (Directory.Exists(bootPathGuid))
                        {
                            logger.LogInfo($"EFI bootloader path accessible via volume GUID (no mount): {bootPathGuid}");
                            return (bootPathGuid, guidRoot, true, null);
                        }
                        logger.LogInfo($"ESP volume found (GUID) but boot path not accessible; use RunWithEspPath for access.");
                        return (null, guidRoot, true, "ESP found but boot path not accessible; use RunWithEspPath.");
                    }
                    catch (Exception ex)
                    {
                        logger.LogDebug($"Direct volume GUID access failed: {ex.Message}");
                        logger.LogInfo($"ESP volume found (GUID) but access failed; use RunWithEspPath for access.");
                        return (null, guidRoot, true, $"ESP found but access failed: {ex.Message}; use RunWithEspPath.");
                    }
                }
            }
            
            logger.LogDebug($"Checked {volumeCount} volumes, no ESP volume found by label.");
        }
        catch (Exception ex)
        {
            logger.LogError("Error querying Win32_Volume for EFI partition", ex);
        }

        // No ESP volume found
        return (null, null, false, "ESP volume not found.");
    }

    private static (string? path, string? root, bool found, string? error) FindLegacyBootloaderPath()
    {
        var logger = LoggingService.Instance;
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var sysRoot = Path.GetPathRoot(sys)?.TrimEnd('\\');
        logger.LogDebug($"System folder: {sys}, System root: {sysRoot}");
        
        if (string.IsNullOrEmpty(sysRoot))
        {
            logger.LogError("Could not determine system root drive");
            return (null, null, false, "Could not determine system root.");
        }

        var bootPath = Path.Combine(sysRoot, LegacyBootRelativePath);
        logger.LogDebug($"Checking legacy boot path: {bootPath}");
        if (Directory.Exists(bootPath))
        {
            logger.LogInfo($"Legacy bootloader path found: {bootPath}");
            return (bootPath, sysRoot, true, null);
        }

        var winBoot = Path.Combine(sysRoot, "Windows", LegacyBootRelativePath);
        logger.LogDebug($"Checking Windows boot path: {winBoot}");
        if (Directory.Exists(winBoot))
        {
            logger.LogInfo($"Legacy bootloader path found: {winBoot}");
            return (winBoot, sysRoot, true, null);
        }

        logger.LogError($"Legacy Boot folder not found. Checked: {bootPath} and {winBoot}");
        return (null, sysRoot, false, "Legacy Boot folder not found.");
    }

    private static (BootloaderFileCategory category, bool required) ClassifyBootloaderFile(string fileName, bool isUefi)
    {
        if (UefiBootManagerFiles.Contains(fileName) || LegacyBootManagerFiles.Contains(fileName))
            return (BootloaderFileCategory.BootManager, true);
        if (WindowsLoaderFiles.Contains(fileName))
            return (BootloaderFileCategory.WindowsLoader, true);
        if (ResumeLoaderFiles.Contains(fileName))
            return (BootloaderFileCategory.ResumeLoader, true);
        if (MemTestFiles.Contains(fileName))
            return (BootloaderFileCategory.MemTest, false);
        if (string.Equals(fileName, "BCD", StringComparison.OrdinalIgnoreCase))
            return (BootloaderFileCategory.BcdStore, true);
        if (string.Equals(fileName, "boot.sdi", StringComparison.OrdinalIgnoreCase))
            return (BootloaderFileCategory.BootSdi, true);
        if (fileName.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
            return (BootloaderFileCategory.FontOrResource, false);
        if (fileName.EndsWith(".efi", StringComparison.OrdinalIgnoreCase))
            return (BootloaderFileCategory.FontOrResource, false);
        return (BootloaderFileCategory.Unknown, false);
    }

    private static string? FindUnusedDriveLetter()
    {
        var used = new HashSet<char>();
        foreach (var d in DriveInfo.GetDrives())
        {
            if (d.Name.Length >= 2)
                used.Add(char.ToUpperInvariant(d.Name[0]));
        }

        for (var c = 'D'; c <= 'Z'; c++)
        {
            if (!used.Contains(c))
                return $"{c}:";
        }
        return null;
    }

    private static (string? path, string? root, bool found, string? error) TryMountEspViaPowerShell(string driveLetter)
    {
        var logger = LoggingService.Instance;
        logger.LogInfo("Attempting to mount ESP using PowerShell Get-Partition");
        
        try
        {
            var drive = driveLetter.TrimEnd(':');
            // Escape $ characters for PowerShell - use $$ to get a literal $ in the output
            var psScript = $"$esp = Get-Partition | Where-Object {{$$_.GptType -eq '{EspGptTypeGuid}'}} | Select-Object -First 1; if ($$esp) {{ Add-PartitionAccessPath -DiskNumber $$esp.DiskNumber -PartitionNumber $$esp.PartitionNumber -AssignDriveLetter '{drive}'; '{drive}:' }} else {{ '' }}";

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{psScript}\"",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };

            logger.LogDebug($"Executing PowerShell to mount ESP");
            using var p = Process.Start(psi);
            if (p == null)
            {
                logger.LogError("Failed to start PowerShell process");
                return (null, null, false, "Failed to start PowerShell.");
            }
            p.WaitForExit(30_000);

            var stdout = p.StandardOutput.ReadToEnd().Trim();
            var stderr = p.StandardError.ReadToEnd();
            logger.LogDebug($"PowerShell exit code: {p.ExitCode}");
            if (!string.IsNullOrEmpty(stdout))
                logger.LogDebug($"PowerShell stdout: {stdout}");
            if (!string.IsNullOrEmpty(stderr))
                logger.LogWarning($"PowerShell stderr: {stderr}");

            if (p.ExitCode != 0 || string.IsNullOrEmpty(stdout))
            {
                logger.LogError($"PowerShell method failed: {stderr}");
                return (null, null, false, $"PowerShell mount failed: {stderr}");
            }

            var bootPath = Path.Combine(driveLetter, EfiBootRelativePath);
            logger.LogDebug($"Checking PowerShell-mounted boot path: {bootPath}");
            if (Directory.Exists(bootPath))
            {
                logger.LogInfo($"EFI bootloader path found via PowerShell: {bootPath}");
                return (bootPath, driveLetter, true, null);
            }

            UnmountVolume(driveLetter);
            return (null, null, false, "ESP mounted via PowerShell but EFI\\Microsoft\\Boot not found.");
        }
        catch (Exception ex)
        {
            logger.LogError("Exception while mounting ESP with PowerShell", ex);
            return (null, null, false, ex.Message);
        }
    }

    /// <summary>
    /// Unmounts a volume previously mounted with mountvol (e.g. ESP). Call when done using the path.
    /// </summary>
    public static void UnmountVolume(string drive)
    {
        try
        {
            var mountVol = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "mountvol.exe");
            var psi = new ProcessStartInfo
            {
                FileName = mountVol,
                Arguments = $"\"{drive}\" /D",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(5_000);
        }
        catch { /* ignore */ }
    }
}
