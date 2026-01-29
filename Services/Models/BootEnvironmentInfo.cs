namespace DUMB.Services.Models;

/// <summary>
/// Boot firmware type.
/// </summary>
public enum BootFirmwareType
{
    Unknown = 0,
    Other = 1,
    LegacyBios = 2,
    Uefi = 3,
}

/// <summary>
/// Result of boot environment detection.
/// </summary>
public sealed class BootEnvironmentInfo
{
    /// <summary>Raw FirmwareType from WMI (1=Other, 2=Unknown, 3=Legacy, 4=UEFI).</summary>
    public int RawFirmwareType { get; init; }

    /// <summary>Resolved firmware type.</summary>
    public BootFirmwareType FirmwareType { get; init; }

    /// <summary>True if system booted via UEFI.</summary>
    public bool IsUefi => FirmwareType == BootFirmwareType.Uefi;

    /// <summary>True if system booted via Legacy BIOS.</summary>
    public bool IsLegacy => FirmwareType == BootFirmwareType.LegacyBios;

    /// <summary>Path to bootloader directory (e.g. X:\EFI\Microsoft\Boot or C:\Boot).</summary>
    public string? BootloaderPath { get; init; }

    /// <summary>Root path (drive or volume) containing bootloader, if known.</summary>
    public string? BootVolumeRoot { get; init; }

    /// <summary>Whether the bootloader directory was found and is accessible.</summary>
    public bool BootloaderPathFound { get; init; }

    /// <summary>Optional error message when detection failed.</summary>
    public string? Error { get; init; }
}
