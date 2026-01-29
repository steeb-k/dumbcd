using System;
using System.Collections.Generic;
using System.Linq;

namespace DUMB.Services.Models;

/// <summary>
/// Drive information for a BCD file: disk number, model, and mounted drive letters.
/// </summary>
public sealed class BcdDriveInfo
{
    public int DiskNumber { get; init; }
    public string Model { get; init; } = string.Empty;
    public IReadOnlyList<string> DriveLetters { get; init; } = Array.Empty<string>();
    public bool IsEfi { get; init; }

    public string Summary
    {
        get
        {
            var type = IsEfi ? "[EFI]" : "[Legacy]";
            var driveLettersFormatted = DriveLetters.Count > 0
                ? string.Join(", ", DriveLetters.Select(d => d.EndsWith("\\") ? d : d + "\\"))
                : "(no drive letters)";
            return $"{type} Disk {DiskNumber} • {Model?.TrimEnd() ?? "Unknown"} • {driveLettersFormatted}";
        }
    }
}
