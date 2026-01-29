using System;
using System.Collections.Generic;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using DUMB.Services.Models;

namespace DUMB.Services;

/// <summary>
/// Service for disk and partition management
/// </summary>
public class DiskService
{
    /// <summary>
    /// Gets drive info (disk number, model, drive letters) for the volume containing the given path.
    /// Returns null if the path cannot be resolved or disk info is unavailable.
    /// </summary>
    /// <param name="path">The file path (e.g., BCD file path). Used to determine if it's EFI (contains "EFI") or Legacy.</param>
    public static BcdDriveInfo? GetDriveInfoForPath(string path)
    {
        var logger = LoggingService.Instance;
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (!path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
                path = Path.GetFullPath(path);
        }
        catch { return null; }
        string? volumeRoot = null;

        try
        {
            if (path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
            {
                var end = path.IndexOf('}', 10);
                if (end > 10)
                {
                    // Extract "Volume{guid}" from "\\?\Volume{guid}"
                    var vol = path.Substring(4, end - 3);
                    volumeRoot = $@"\\.\{vol}";
                    logger.LogDebug($"GetDriveInfoForPath: Extracted volume GUID path: {volumeRoot}");
                }
                else
                {
                    logger.LogWarning($"GetDriveInfoForPath: Could not find closing brace in path: {path}");
                }
            }
            if (string.IsNullOrEmpty(volumeRoot))
            {
                var sb = new StringBuilder(512);
                if (!Native.GetVolumePathNameW(path, sb, (uint)sb.Capacity))
                {
                    logger.LogWarning($"GetDriveInfoForPath: GetVolumePathNameW failed for: {path}");
                    return null;
                }
                var mount = sb.ToString().TrimEnd('\\', '/');
                if (mount.Length >= 2 && mount[1] == ':')
                {
                    volumeRoot = $@"\\.\{mount[0]}:";
                    logger.LogDebug($"GetDriveInfoForPath: Using drive letter path: {volumeRoot}");
                }
                else
                {
                    logger.LogWarning($"GetDriveInfoForPath: Could not determine drive letter from mount: {mount}");
                    return null;
                }
            }

            const uint GENERIC_READ = 0x80000000;
            uint diskNumber;
            logger.LogDebug($"GetDriveInfoForPath: Opening volume: {volumeRoot}");
            using (var h = Native.CreateFileW(volumeRoot, GENERIC_READ, FileShare.Read | FileShare.Write, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    var err = Marshal.GetLastWin32Error();
                    logger.LogWarning($"GetDriveInfoForPath: CreateFileW failed for {volumeRoot}, error: {err}");
                    return null;
                }
                var vde = new Native.VOLUME_DISK_EXTENTS();
                var sz = Marshal.SizeOf<Native.VOLUME_DISK_EXTENTS>();
                var ptr = Marshal.AllocHGlobal(sz);
                try
                {
                    if (!Native.DeviceIoControl(h, Native.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, IntPtr.Zero, 0, ptr, (uint)sz, out _, IntPtr.Zero))
                    {
                        var err = Marshal.GetLastWin32Error();
                        logger.LogWarning($"GetDriveInfoForPath: DeviceIoControl failed, error: {err}");
                        return null;
                    }
                    vde = Marshal.PtrToStructure<Native.VOLUME_DISK_EXTENTS>(ptr);
                    if (vde.NumberOfDiskExtents == 0)
                    {
                        logger.LogWarning($"GetDriveInfoForPath: No disk extents found");
                        return null;
                    }
                    diskNumber = vde.Extent.DiskNumber;
                    logger.LogDebug($"GetDriveInfoForPath: Found disk number: {diskNumber}");
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }

            string model = "Unknown";
            try
            {
                using var sd = new ManagementObjectSearcher($"SELECT Model FROM Win32_DiskDrive WHERE Index = {diskNumber}");
                foreach (var d in sd.Get())
                {
                    model = (d["Model"]?.ToString() ?? "Unknown").TrimEnd();
                    break;
                }
            }
            catch { /* ignore */ }

            var letters = new List<string>();
            try
            {
                // Get the set of ACTUALLY existing drive letters from Win32_Volume (same source as BootloaderService)
                // This is the authoritative source - if it's not in Win32_Volume, it doesn't exist
                var actualDrives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    using var volSearcher = new ManagementObjectSearcher("SELECT DriveLetter FROM Win32_Volume WHERE DriveLetter IS NOT NULL");
                    foreach (ManagementBaseObject vol in volSearcher.Get())
                    {
                        var driveLetter = vol["DriveLetter"]?.ToString();
                        if (!string.IsNullOrEmpty(driveLetter))
                        {
                            actualDrives.Add(driveLetter);
                            logger.LogDebug($"GetDriveInfoForPath: Drive letter from Win32_Volume: {driveLetter}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning($"GetDriveInfoForPath: Error querying Win32_Volume for drive letters: {ex.Message}");
                }

                // Now get drive letters from WMI for partitions on this disk, but only include ones from Win32_Volume
                using var sp = new ManagementObjectSearcher(
                    $"SELECT * FROM Win32_DiskPartition WHERE DiskIndex = {diskNumber}");
                foreach (ManagementBaseObject p in sp.Get())
                {
                    using var part = (ManagementObject)p;
                    try
                    {
                        foreach (var ld in part.GetRelated("Win32_LogicalDisk"))
                        {
                            var did = ld["DeviceID"]?.ToString();
                            if (!string.IsNullOrEmpty(did) && actualDrives.Contains(did))
                            {
                                if (!letters.Contains(did))
                                {
                                    letters.Add(did);
                                    logger.LogDebug($"GetDriveInfoForPath: Drive letter {did} exists on disk {diskNumber}");
                                }
                            }
                            else if (!string.IsNullOrEmpty(did))
                            {
                                logger.LogDebug($"GetDriveInfoForPath: Drive letter {did} reported by WMI but not in Win32_Volume (stale)");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogDebug($"GetDriveInfoForPath: GetRelated failed for partition: {ex.Message}");
                    }
                }
                logger.LogDebug($"GetDriveInfoForPath: Found {letters.Count} verified drive letters on disk {diskNumber}: {string.Join(", ", letters)}");
            }
            catch (Exception ex)
            {
                logger.LogWarning($"GetDriveInfoForPath: Error collecting drive letters: {ex.Message}");
            }

            // Determine if this is an EFI BCD (path contains "EFI") or Legacy/MBR
            var isEfi = path.Contains("EFI", StringComparison.OrdinalIgnoreCase);
            
            var result = new BcdDriveInfo
            {
                DiskNumber = (int)diskNumber,
                Model = model,
                DriveLetters = letters,
                IsEfi = isEfi
            };
            logger.LogInfo($"GetDriveInfoForPath: Success - {result.Summary}");
            return result;
        }
        catch (Exception ex)
        {
            logger.LogError($"GetDriveInfoForPath: Exception for path {path}", ex);
            return null;
        }
    }

    /// <summary>
    /// Gets a list of available disks
    /// </summary>
    public async Task<List<DiskInfo>> GetDisksAsync()
    {
        var disks = new List<DiskInfo>();

        try
        {
            // Use WMI to get disk information
            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive");
            
            await Task.Run(() =>
            {
                foreach (ManagementObject disk in searcher.Get())
                {
                    var diskInfo = new DiskInfo
                    {
                        Index = Convert.ToInt32(disk["Index"]),
                        Model = disk["Model"]?.ToString() ?? "Unknown",
                        Size = Convert.ToUInt64(disk["Size"] ?? 0),
                        InterfaceType = disk["InterfaceType"]?.ToString() ?? "Unknown",
                        MediaType = disk["MediaType"]?.ToString() ?? "Unknown"
                    };
                    disks.Add(diskInfo);
                }
            });
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error getting disks: {ex.Message}");
        }

        return disks;
    }

    /// <summary>
    /// Formats a disk with GPT layout and creates an EFI boot partition
    /// </summary>
    public async Task<bool> FormatDiskWithGptAsync(int diskIndex, bool createEfiPartition = true)
    {
        try
        {
            // This will require using diskpart or direct disk management APIs
            // For now, this is a placeholder
            // TODO: Implement actual disk formatting using diskpart or Win32 APIs
            
            await Task.Delay(100); // Placeholder
            return false; // Not implemented yet
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error formatting disk: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Formats a disk with MBR layout
    /// </summary>
    public async Task<bool> FormatDiskWithMbrAsync(int diskIndex)
    {
        try
        {
            // TODO: Implement MBR formatting
            await Task.Delay(100); // Placeholder
            return false; // Not implemented yet
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error formatting disk: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Gets partitions on a disk
    /// </summary>
    public async Task<List<PartitionInfo>> GetPartitionsAsync(int diskIndex)
    {
        var partitions = new List<PartitionInfo>();

        try
        {
            // TODO: Implement partition enumeration
            await Task.Delay(100); // Placeholder
        }
        catch (Exception ex)
        {
            // TODO: Log error
            Console.WriteLine($"Error getting partitions: {ex.Message}");
        }

        return partitions;
    }
}

/// <summary>
/// Information about a disk
/// </summary>
public class DiskInfo
{
    public int Index { get; set; }
    public string Model { get; set; } = string.Empty;
    public ulong Size { get; set; }
    public string InterfaceType { get; set; } = string.Empty;
    public string MediaType { get; set; } = string.Empty;
}

/// <summary>
/// Information about a partition
/// </summary>
public class PartitionInfo
{
    public int Index { get; set; }
    public string Type { get; set; } = string.Empty;
    public ulong Size { get; set; }
    public string FileSystem { get; set; } = string.Empty;
    public string DriveLetter { get; set; } = string.Empty;
}