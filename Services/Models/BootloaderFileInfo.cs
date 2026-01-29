namespace DUMB.Services.Models;

/// <summary>
/// Category of bootloader file.
/// </summary>
public enum BootloaderFileCategory
{
    Unknown,
    /// <summary>UEFI boot manager (bootmgfw.efi, bootmgr.efi).</summary>
    BootManager,
    /// <summary>Windows loader (winload.efi/exe).</summary>
    WindowsLoader,
    /// <summary>Resume loader (winresume.efi/exe).</summary>
    ResumeLoader,
    /// <summary>Memory diagnostics (memtest.efi/exe).</summary>
    MemTest,
    /// <summary>BCD store.</summary>
    BcdStore,
    /// <summary>Boot SDI image.</summary>
    BootSdi,
    /// <summary>Font or resource under Boot.</summary>
    FontOrResource,
}

/// <summary>
/// Information about a single bootloader file.
/// </summary>
public sealed class BootloaderFileInfo
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public long Length { get; init; }
    public BootloaderFileCategory Category { get; init; }
    public bool IsRequired { get; init; }
}
