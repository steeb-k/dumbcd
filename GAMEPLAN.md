# D.U.M.B. Development Gameplan

## Phase 1: Bootloader Firmware Detection & Copying

### 1.1 Detect Current Boot Environment
**Goal**: Identify the currently-booted Windows installation and locate bootloader files

**Tasks**:
- [x] Create `BootloaderService.cs` to handle bootloader operations
- [x] Detect EFI System Partition (ESP) location
  - Query `\EFI\Microsoft\Boot\` on ESP
  - Use WMI (`Win32_Volume`) to find ESP drive letter (if mounted)
  - Fallback: Use `mountvol X: /S` to mount ESP to temp drive
- [x] Detect boot mode (UEFI vs Legacy BIOS)
  - Check firmware type via WMI (`Win32_ComputerSystem.FirmwareType`: 3=Legacy, 4=UEFI)
  - Legacy: use `C:\Boot` or `C:\Windows\Boot`
- [x] Identify bootloader files needed:
  - **UEFI**: `bootmgfw.efi`, `bootmgr.efi`, `memtest.efi` (optional)
  - **Legacy**: `bootmgr`, `bootmgr.exe`, `memtest.exe` (optional)
  - **Common**: `BCD`, `boot.sdi`, `winload.efi`/`winload.exe`, `winresume.efi`/`winresume.exe`
  - `EnumerateBootloaderFilesAsync` lists and categorizes files

### 1.2 Copy Bootloader from Current Installation
**Goal**: Copy bootloader files from the running Windows installation

**Tasks**:
- [ ] Mount ESP if not already mounted (may require special handling for USB)
- [ ] Copy bootloader files from `\EFI\Microsoft\Boot\` (UEFI) or `\Boot\` (Legacy)
- [ ] Handle file permissions (may need to take ownership)
- [ ] Verify file integrity after copy
- [ ] Create progress reporting for UI

### 1.3 Extract Bootloader from Windows Media
**Goal**: Fallback option to extract bootloader from Windows ISO/USB media

**Tasks**:
- [ ] Create media detection service
  - Detect Windows ISO files
  - Detect Windows USB installation media
  - Detect mounted Windows installation media
- [ ] Extract bootloader from `boot.wim` or `install.wim`
  - Use `dism.exe` or `wimlib` to mount/extract WIM files
  - Locate bootloader files within WIM structure
  - Alternative: Direct file access if media structure is known
- [ ] Handle different Windows versions (10, 11, Server variants)
- [ ] Extract architecture-specific files (x64, x86, ARM64)

### 1.4 Bootloader File Management
**Goal**: Organize and manage bootloader files

**Tasks**:
- [ ] Create bootloader file inventory/validation
- [ ] Verify bootloader file versions match Windows version
- [ ] Handle multiple Windows versions (if extracting from media)
- [ ] Create bootloader file cache/storage system

## Phase 2: BCD Generation from Scratch

### 2.1 BCD Store Creation
**Goal**: Create a new, functional BCD store

**Tasks**:
- [ ] Enhance `BcdService.CreateBcdAsync()` to create complete BCD structure
- [ ] Create BCD objects using `bcdedit.exe`:
  - Boot Manager (`{bootmgr}`)
  - Windows Boot Loader entries
  - Memory Tester entries (optional)
- [ ] Set proper BCD object properties:
  - `device`, `osdevice`, `path`, `systemroot`
  - `description`, `locale`, `inherit`
  - Boot sequence and timeout

### 2.2 BCD Entry Configuration
**Goal**: Configure BCD entries for specific Windows installations

**Tasks**:
- [ ] Create Windows Boot Loader entry
- [ ] Link bootloader files to BCD entries
- [ ] Configure boot parameters (safe mode, debug, etc.)
- [ ] Set default boot entry
- [ ] Configure boot menu timeout

### 2.3 BCD Validation
**Goal**: Ensure created BCD is valid and bootable

**Tasks**:
- [ ] Validate BCD structure using `bcdedit.exe /enum all`
- [ ] Verify all required objects exist
- [ ] Check file paths are correct
- [ ] Test BCD can be opened/read

## Phase 3: Integration & UI

### 3.1 Bootloader Selection UI
**Goal**: Allow user to choose bootloader source

**Tasks**:
- [ ] Create bootloader source selection dialog
  - Option 1: Copy from current Windows installation
  - Option 2: Extract from Windows media (ISO/USB)
- [ ] Display detected bootloader information
- [ ] Show bootloader file list and sizes
- [ ] Progress indicator for bootloader copy/extraction

### 3.2 BCD Generation Wizard
**Goal**: Guide user through BCD creation process

**Tasks**:
- [ ] Create multi-step wizard UI
  - Step 1: Select target disk/partition
  - Step 2: Choose bootloader source
  - Step 3: Configure BCD settings
  - Step 4: Review and create
- [ ] Integrate with `BcdService` and `BootloaderService`
- [ ] Error handling and user feedback
- [ ] Success confirmation

### 3.3 Bootloader Management UI
**Goal**: View and manage bootloader files

**Tasks**:
- [ ] Display bootloader file inventory
- [ ] Show bootloader source information
- [ ] Allow manual bootloader file selection
- [ ] Bootloader file validation status

## Phase 4: Advanced Features

### 4.1 Multiple Boot Configurations
**Goal**: Support multiple Windows installations

**Tasks**:
- [ ] Detect multiple Windows installations
- [ ] Create separate BCD entries for each
- [ ] Boot menu configuration

### 4.2 Bootloader Version Management
**Goal**: Handle different bootloader versions

**Tasks**:
- [ ] Detect bootloader version
- [ ] Match bootloader to Windows version
- [ ] Warn about version mismatches

### 4.3 Legacy BIOS Support
**Goal**: Full support for MBR/legacy boot

**Tasks**:
- [ ] Copy legacy bootloader files (`bootmgr`, etc.)
- [ ] Create MBR boot sector
- [ ] Configure legacy BCD structure

## Technical Considerations

### Bootloader File Locations

**UEFI (Current Installation)**:
- Primary: `\EFI\Microsoft\Boot\` on ESP
- ESP typically at: `\Device\HarddiskVolumeX\EFI\Microsoft\Boot\`
- May need to mount ESP: `mountvol X: /S` (if not already mounted)

**Legacy BIOS (Current Installation)**:
- Primary: `C:\Boot\` or `C:\Windows\Boot\`
- Boot sector: First sector of active partition

**Windows Media (ISO/USB)**:
- Boot files in root: `bootmgr`, `bootmgr.efi`
- In `sources\boot.wim`: Mount WIM to extract files
- Structure: `\Windows\Boot\EFI\` or `\Windows\Boot\PCAT\`

### Key Bootloader Files

**UEFI**:
- `bootmgfw.efi` - Main boot manager
- `bootmgr.efi` - Alternative boot manager
- `winload.efi` - Windows loader
- `winresume.efi` - Resume from hibernation
- `memtest.efi` - Memory diagnostics

**Legacy**:
- `bootmgr` - Main boot manager
- `winload.exe` - Windows loader
- `winresume.exe` - Resume from hibernation
- `memtest.exe` - Memory diagnostics

**Common**:
- `BCD` - Boot Configuration Data
- `boot.sdi` - System Deployment Image
- `fonts\` - Boot font files
- `Resources\` - Boot resources

### Implementation Notes

1. **ESP Mounting**: Windows may not allow mounting ESP on USB drives. May need to:
   - Use direct disk access APIs
   - Use `diskpart` with scripts
   - Use third-party libraries

2. **WIM File Extraction**: Options:
   - Use `dism.exe` (built-in, requires admin)
   - Use `wimlib` (third-party, more control)
   - Direct file access if structure is known

3. **File Permissions**: Bootloader files may require:
   - Taking ownership
   - Adjusting ACLs
   - Running as SYSTEM (may need `psexec` or similar)

4. **BCD Paths**: BCD entries use device paths:
   - UEFI: `partition=GUID:` format
   - Legacy: `partition=C:` format
   - Must match actual partition layout

## Dependencies & Tools

- **bcdedit.exe**: Built-in Windows tool for BCD manipulation
- **diskpart.exe**: Disk and partition management
- **dism.exe**: WIM file manipulation
- **mountvol.exe**: Volume mounting
- **WMI**: System information queries
- **Win32 APIs**: Direct disk/partition access (may be needed)

## Risk Areas

1. **ESP Access on USB**: Windows restrictions may require workarounds
2. **File Permissions**: Bootloader files are protected
3. **BCD Path Resolution**: Must correctly identify partition GUIDs
4. **Bootloader Version Matching**: Mismatched versions may cause boot failures
5. **WIM Extraction**: Large files, may be slow

## Next Steps

1. Start with Phase 1.1 - Bootloader detection from current installation
2. Implement basic bootloader file copying
3. Test with a USB drive
4. Add Windows media extraction as fallback
5. Integrate with BCD generation
