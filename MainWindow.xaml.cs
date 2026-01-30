using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using DUMB.Services;
using DUMB.Services.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Shapes;
using System.Reflection;
using WinRT.Interop;

namespace DUMB;

public sealed partial class MainWindow : Window
{
    private readonly ObservableCollection<DetectedBcdItem> _detectedBcds = new();

    public MainWindow()
    {
        try
        {
            this.InitializeComponent();
            DetectedBcdsList.ItemsSource = _detectedBcds;

            var logPath = LoggingService.Instance.GetLogFilePath();
            if (!string.IsNullOrEmpty(logPath))
                LoggingService.Instance.LogInfo($"Logging to: {logPath}");

            // Configure modern window appearance
            ConfigureModernWindow();
            
            // Set window size and center it
            var displayArea = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(this.AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            var centerX = displayArea.WorkArea.X + (displayArea.WorkArea.Width - 1200) / 2;
            var centerY = displayArea.WorkArea.Y + (displayArea.WorkArea.Height - 800) / 2;
            
            this.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(centerX, centerY, 1200, 800));
            this.AppWindow.Show();
            
            // Set minimum window size after window is shown
            SetMinimumWindowSize();
            
            // Set up settings overlay size constraints
            this.SizeChanged += MainWindow_SizeChanged;
            UpdateSettingsOverlaySize();
            
            // Trigger BCD detection immediately after window is shown
            // Use DispatcherQueue to ensure UI is ready
            var dispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            dispatcherQueue.TryEnqueue(async () =>
            {
                await DetectBcdsAsync();
            });
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Exception in MainWindow constructor: {ex.Message}");
            System.Diagnostics.Debug.WriteLine($"Stack trace: {ex.StackTrace}");
            throw;
        }
    }

    private void ConfigureModernWindow()
    {
        // Enable rounded corners
        if (Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported())
        {
            this.AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            
            // Detect current theme and set appropriate button colors
            var rootElement = this.Content as Microsoft.UI.Xaml.FrameworkElement;
            var currentTheme = rootElement?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default;
            
            // Make title bar buttons transparent to show backdrop
            this.AppWindow.TitleBar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            this.AppWindow.TitleBar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            
            // Set button foreground colors based on theme
            if (currentTheme == Microsoft.UI.Xaml.ElementTheme.Light)
            {
                // Light mode: dark buttons on light background
                this.AppWindow.TitleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 0, 0, 0);
                this.AppWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 128, 128, 128);
            }
            else
            {
                // Dark mode: light buttons on dark background
                this.AppWindow.TitleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);
                this.AppWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 128, 128, 128);
            }
            
            // Listen for theme changes to update button colors
            if (rootElement != null)
            {
                rootElement.ActualThemeChanged += (s, e) =>
                {
                    var theme = rootElement.ActualTheme;
                    if (theme == Microsoft.UI.Xaml.ElementTheme.Light)
                    {
                        this.AppWindow.TitleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 0, 0, 0);
                        this.AppWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 128, 128, 128);
                    }
                    else
                    {
                        this.AppWindow.TitleBar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);
                        this.AppWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 128, 128, 128);
                    }
                    UpdateThemeColors();
                    UpdateAllSelectionIndicators();
                };
            }
            
            // Set the custom title bar
            this.SetTitleBar(AppTitleBar);
        }

        // Update border and settings colors based on theme
        UpdateThemeColors();

        // Enable rounded corners (Windows 11)
        if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
        {
            this.SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        }
        else if (Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported())
        {
            this.SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop();
        }

        // Configure window presenter for modern look (rounded corners are automatic on Windows 11)
        var presenter = this.AppWindow.Presenter as Microsoft.UI.Windowing.OverlappedPresenter;
        if (presenter != null)
        {
            // Remove border for seamless modern look
            presenter.IsMaximizable = true;
            presenter.IsMinimizable = true;
            presenter.IsResizable = true;
        }
    }

    private void UpdateThemeColors()
    {
        var rootElement = this.Content as Microsoft.UI.Xaml.FrameworkElement;
        var currentTheme = rootElement?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default;
        
        // Update main content border and background colors
        if (MainContentBorder != null)
        {
            if (currentTheme == Microsoft.UI.Xaml.ElementTheme.Light)
            {
                // Light mode: gray border, white background
                MainContentBorder.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 224, 224, 224));
                MainContentBorder.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255));
            }
            else
            {
                // Dark mode: use default system colors
                var systemBorderBrush = Microsoft.UI.Xaml.Application.Current.Resources["SystemControlForegroundBaseLowBrush"] as Microsoft.UI.Xaml.Media.SolidColorBrush;
                if (systemBorderBrush != null)
                {
                    MainContentBorder.BorderBrush = systemBorderBrush;
                }
                else
                {
                    MainContentBorder.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 100, 100));
                }
                
                var systemBackgroundBrush = Microsoft.UI.Xaml.Application.Current.Resources["SystemControlBackgroundBaseLowBrush"] as Microsoft.UI.Xaml.Media.SolidColorBrush;
                if (systemBackgroundBrush != null)
                {
                    MainContentBorder.Background = systemBackgroundBrush;
                }
            }
        }
        
        // Update outer area (MainContentGrid) background color
        if (MainContentGrid != null)
        {
            if (currentTheme == Microsoft.UI.Xaml.ElementTheme.Light)
            {
                // Light mode: gray background (outside the border)
                MainContentGrid.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 240, 240, 240));
            }
            else
            {
                // Dark mode: use default (transparent or system background)
                MainContentGrid.Background = null; // Let it use the window background
            }
        }
        
        // Update settings window text colors
        if (SettingsOverlay != null)
        {
            var settingsTextBlocks = FindVisualChildren<Microsoft.UI.Xaml.Controls.TextBlock>(SettingsOverlay);
            foreach (var textBlock in settingsTextBlocks)
            {
                if (textBlock.Name != "SettingsTitleTextBlock" && currentTheme == Microsoft.UI.Xaml.ElementTheme.Light)
                {
                    // Light mode: use dark text on white background
                    textBlock.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 31, 31, 31));
                }
            }
        }
        
        // Update selection indicators when theme changes
        UpdateAllSelectionIndicators();
    }

    private static System.Collections.Generic.IEnumerable<T> FindVisualChildren<T>(Microsoft.UI.Xaml.DependencyObject parent) where T : Microsoft.UI.Xaml.DependencyObject
    {
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T t)
                yield return t;
            
            foreach (var childOfChild in FindVisualChildren<T>(child))
                yield return childOfChild;
        }
    }

    private void SetMinimumWindowSize()
    {
        // Use SizeChanged event to enforce minimum size instead of window subclassing
        this.AppWindow.Changed += AppWindow_Changed;
    }

    private void AppWindow_Changed(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
    {
        if (args.DidSizeChange)
        {
            const int minWidth = 640;
            const int minHeight = 480;
            
            var currentSize = sender.Size;
            var newWidth = Math.Max(minWidth, currentSize.Width);
            var newHeight = Math.Max(minHeight, currentSize.Height);
            
            if (newWidth != currentSize.Width || newHeight != currentSize.Height)
            {
                sender.Resize(new Windows.Graphics.SizeInt32(newWidth, newHeight));
            }
        }
    }

    private async void DetectBcdsButton_Click(object sender, RoutedEventArgs e)
    {
        await DetectBcdsAsync();
    }

    private async System.Threading.Tasks.Task DetectBcdsAsync()
    {
        DetectBcdsButton.IsEnabled = false;
        
        // Clear results and show spinner
        _detectedBcds.Clear();
        DetectedBcdsList.Visibility = Visibility.Collapsed;
        DetectedBcdsEmpty.Visibility = Visibility.Collapsed;
        LoadingOverlay.Visibility = Visibility.Visible;
        
        var logger = LoggingService.Instance;
        logger.LogInfo("=== Detect BCDs button clicked ===");

        try
        {
            var svc = new BootloaderService();
            var env = await svc.DetectBootEnvironmentAsync();
            logger.LogInfo($"Boot environment: {env.FirmwareType}, Boot path found: {env.BootloaderPathFound}, Path: {env.BootloaderPath ?? "(null)"}");
            
            var files = await svc.EnumerateBootloaderFilesAsync(ct: default);
            logger.LogInfo($"Enumerated {files.Count} bootloader files total");

            _detectedBcds.Clear();
            var bcds = files.Where(f => f.Category == BootloaderFileCategory.BcdStore).ToList();
            logger.LogInfo($"Found {bcds.Count} BCD files");
            
            // Log all file categories for debugging
            var categories = files.GroupBy(f => f.Category).Select(g => $"{g.Key}: {g.Count()}").ToList();
            logger.LogDebug($"File categories: {string.Join(", ", categories)}");
            
            foreach (var b in bcds)
            {
                logger.LogInfo($"BCD found: {b.FullPath}");
                
                // Exclude installation media BCDs (mounted ISO/DVD): paths under Windows\Boot\DVD are always setup media.
                // When an ISO is mounted as a folder on C:\, these live on the system volume so drive-type check doesn't catch them.
                if (IsInstallationMediaBcdPath(b.FullPath))
                {
                    logger.LogInfo($"Skipping installation media BCD (DVD/ISO): {b.FullPath}");
                    continue;
                }
                
                // Check if this is an excluded drive type (CD-ROM, network, RAM disk) - skip read-only/non-writable media
                if (IsExcludedDriveType(b.FullPath))
                {
                    logger.LogInfo($"Skipping excluded drive type: {b.FullPath}");
                    continue;
                }
                
                var driveInfo = DiskService.GetDriveInfoForPath(b.FullPath);
                if (driveInfo == null)
                {
                    // If GetDriveInfoForPath returns null, it might be an excluded drive type (DeviceIoControl fails)
                    // Double-check with IsExcludedDriveType before skipping
                    if (IsExcludedDriveType(b.FullPath))
                    {
                        logger.LogInfo($"Skipping excluded drive type (detected via GetDriveInfoForPath failure): {b.FullPath}");
                        continue;
                    }
                    logger.LogWarning($"GetDriveInfoForPath returned null for: {b.FullPath}");
                }
                else
                {
                    logger.LogInfo($"Drive info for {b.FullPath}: {driveInfo.Summary}");
                }
                _detectedBcds.Add(new DetectedBcdItem(b.FullPath, b.FileName, driveInfo));
            }

            var hasBcds = _detectedBcds.Count > 0;
            DetectedBcdsList.Visibility = hasBcds ? Visibility.Visible : Visibility.Collapsed;
            DetectedBcdsEmpty.Visibility = hasBcds ? Visibility.Collapsed : Visibility.Visible;
            
            if (!hasBcds)
            {
                var msg = $"No BCDs found. ";
                if (files.Count == 0)
                    msg += "No bootloader files found. ";
                else
                    msg += $"Found {files.Count} bootloader files but none are BCD stores. ";
                msg += $"Boot path: {env.BootloaderPath ?? "(not found)"}. Check logs for details.";
                DetectedBcdsEmpty.Text = msg;
            }
        }
        catch (Exception ex)
        {
            logger.LogError("Exception in DetectBcdsAsync", ex);
            _detectedBcds.Clear();
            DetectedBcdsList.Visibility = Visibility.Collapsed;
            DetectedBcdsEmpty.Visibility = Visibility.Visible;
            DetectedBcdsEmpty.Text = "Error: " + ex.Message;
        }
        finally
        {
            DetectBcdsButton.IsEnabled = true;
            LoadingOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        ShowSettings();
    }

    private void SettingsDimOverlay_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        HideSettings();
    }

    private void SettingsButton_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // Animate rotation on hover
        var animation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            To = 180,
            Duration = TimeSpan.FromMilliseconds(300),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseInOut }
        };
        
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(animation);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(animation, SettingsIconRotate);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, "Angle");
        storyboard.Begin();
    }

    private void SettingsButton_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // Animate rotation back on exit
        var animation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(300),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseInOut }
        };
        
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(animation);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(animation, SettingsIconRotate);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(animation, "Angle");
        storyboard.Begin();
    }

    private void SettingsCloseButton_Click(object sender, RoutedEventArgs e)
    {
        HideSettings();
    }

    private void MainWindow_SizeChanged(object sender, WindowSizeChangedEventArgs e)
    {
        UpdateSettingsOverlaySize();
    }

    private void UpdateSettingsOverlaySize()
    {
        var windowWidth = this.Bounds.Width;
        var windowHeight = this.Bounds.Height;
        
        if (windowWidth > 0 && windowHeight > 0)
        {
            var maxWidth = windowWidth * 0.75;
            var maxHeight = windowHeight * 0.75;
            SettingsOverlay.Width = maxWidth;
            SettingsOverlay.Height = maxHeight;
            SettingsOverlay.MaxWidth = maxWidth;
            SettingsOverlay.MaxHeight = maxHeight;
        }
    }

    private void ShowSettings()
    {
        UpdateSettingsOverlaySize();
        SettingsDimOverlay.Visibility = Visibility.Visible;
        SettingsOverlay.Visibility = Visibility.Visible;
        SettingsOverlay.Opacity = 0;
        
        // Animate fade-in (quickly)
        var overlayFadeAnimation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut }
        };
        
        var dimFadeAnimation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut }
        };
        
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(overlayFadeAnimation);
        storyboard.Children.Add(dimFadeAnimation);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(overlayFadeAnimation, SettingsOverlay);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(overlayFadeAnimation, "Opacity");
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(dimFadeAnimation, SettingsDimOverlay);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(dimFadeAnimation, "Opacity");
        storyboard.Begin();
    }

    private void HideSettings()
    {
        // Animate fade-out (quickly)
        var overlayFadeAnimation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = 1,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseIn }
        };
        
        var dimFadeAnimation = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation
        {
            From = 1,
            To = 0,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseIn }
        };
        
        var storyboard = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        storyboard.Children.Add(overlayFadeAnimation);
        storyboard.Children.Add(dimFadeAnimation);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(overlayFadeAnimation, SettingsOverlay);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(overlayFadeAnimation, "Opacity");
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(dimFadeAnimation, SettingsDimOverlay);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(dimFadeAnimation, "Opacity");
        
        storyboard.Completed += (s, e) =>
        {
            SettingsOverlay.Visibility = Visibility.Collapsed;
            SettingsDimOverlay.Visibility = Visibility.Collapsed;
        };
        
        storyboard.Begin();
    }

    private void NewBcdButton_Click(object sender, RoutedEventArgs e)
    {
        // TODO: Implement new BCD creation
    }

    private void OpenBcdButton_Click(object sender, RoutedEventArgs e)
    {
        // TODO: Implement BCD opening
    }

    private void FormatDiskButton_Click(object sender, RoutedEventArgs e)
    {
        // TODO: Implement disk formatting
    }

    private void BackupBcdButton_Click(object sender, RoutedEventArgs e)
    {
        // TODO: Implement BCD backup
    }

    private void RestoreBcdButton_Click(object sender, RoutedEventArgs e)
    {
        // TODO: Implement BCD restore
    }

    private void ItemGrid_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // Show backup and restore buttons on hover
        if (sender is Grid grid)
        {
            var actionButtons = FindVisualChild<StackPanel>(grid, "ItemActionButtons");
            if (actionButtons != null)
            {
                actionButtons.Visibility = Visibility.Visible;
            }
            
            // Update selection indicator color on hover - update multiple times to catch visual state changes
            var listViewItem = FindVisualParent<Microsoft.UI.Xaml.Controls.ListViewItem>(grid);
            if (listViewItem != null)
            {
                UpdateSelectionIndicatorColor(listViewItem);
                // Update after multiple delays to catch all visual state transitions
                _ = DispatcherQueue.GetForCurrentThread().TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
                {
                    UpdateSelectionIndicatorColor(listViewItem);
                    // Update again after a slightly longer delay
                    _ = DispatcherQueue.GetForCurrentThread().TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                    {
                        UpdateSelectionIndicatorColor(listViewItem);
                    });
                });
            }
        }
    }

    private void ItemGrid_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // Hide backup and restore buttons when mouse leaves, unless the item is selected
        if (sender is Grid grid)
        {
            // Check if this item is selected
            var listViewItem = FindVisualParent<Microsoft.UI.Xaml.Controls.ListViewItem>(grid);
            bool isSelected = listViewItem?.IsSelected ?? false;
            
            if (!isSelected)
            {
                var actionButtons = FindVisualChild<StackPanel>(grid, "ItemActionButtons");
                if (actionButtons != null)
                {
                    actionButtons.Visibility = Visibility.Collapsed;
                }
            }
            
            // Update selection indicator color when pointer exits (visual state changes back)
            if (listViewItem != null)
            {
                UpdateSelectionIndicatorColor(listViewItem);
                // Update after delay to catch visual state transition
                _ = DispatcherQueue.GetForCurrentThread().TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                {
                    UpdateSelectionIndicatorColor(listViewItem);
                });
            }
        }
    }
    
    private void DetectedBcdsList_ContainerContentChanging(Microsoft.UI.Xaml.Controls.ListViewBase sender, Microsoft.UI.Xaml.Controls.ContainerContentChangingEventArgs args)
    {
        // Update selection indicator color when container is created/updated
        if (args.ItemContainer is Microsoft.UI.Xaml.Controls.ListViewItem listViewItem)
        {
            // Use Loaded event to ensure the visual tree is fully constructed
            listViewItem.Loaded += ListViewItem_Loaded;
            
            // Also try to update immediately in case it's already loaded
            UpdateSelectionIndicatorColor(listViewItem);
        }
    }
    
    private void ListViewItem_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Microsoft.UI.Xaml.Controls.ListViewItem listViewItem)
        {
            UpdateSelectionIndicatorColor(listViewItem);
        }
    }
    
    private void UpdateSelectionIndicatorColor(Microsoft.UI.Xaml.Controls.ListViewItem listViewItem)
    {
        // Find the ListViewItemPresenter
        var presenter = FindVisualChildByName<Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter>(listViewItem);
        if (presenter != null)
        {
            var accentBrush = Microsoft.UI.Xaml.Application.Current.Resources["AccentBrush"] as Microsoft.UI.Xaml.Media.SolidColorBrush;
            if (accentBrush != null)
            {
                // Set CheckBrush property (for checkmark-style indicators)
                presenter.CheckBrush = accentBrush;
                
                // Try to set SelectionIndicatorBrush if the property exists (using reflection)
                try
                {
                    var prop = typeof(Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter).GetProperty("SelectionIndicatorBrush");
                    if (prop != null && prop.CanWrite)
                    {
                        prop.SetValue(presenter, accentBrush);
                    }
                }
                catch
                {
                    // Property doesn't exist or can't be set, continue with other methods
                }
                
                // Update the element immediately - this needs to happen synchronously to override visual states
                UpdateSelectionIndicatorElement(presenter, accentBrush);
            }
        }
    }
    
    private void UpdateSelectionIndicatorElement(Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter presenter, Microsoft.UI.Xaml.Media.SolidColorBrush accentBrush)
    {
        try
        {
            // Look for Border elements (most common for selection indicators)
            var borders = FindVisualChildren<Microsoft.UI.Xaml.Controls.Border>(presenter).ToList();
            foreach (var border in borders)
            {
                var width = border.ActualWidth;
                var height = border.ActualHeight;
                
                // Selection indicator is typically a thin vertical bar (2-4px wide, full height)
                // Also check if it's very narrow or positioned on the left
                // Update ALL narrow borders to ensure we catch the indicator
                if ((width > 0 && width < 8 && height > 20) || 
                    (width > 0 && width < 10 && border.Margin.Left == 0) ||
                    (width > 0 && width < 10 && height > 10))
                {
                    // Force the color by clearing any bindings and setting directly
                    border.ClearValue(Microsoft.UI.Xaml.Controls.Border.BackgroundProperty);
                    border.Background = accentBrush;
                    border.ClearValue(Microsoft.UI.Xaml.Controls.Border.BorderBrushProperty);
                    border.BorderBrush = accentBrush;
                }
            }
            
            // Also check for Rectangle elements (sometimes used for indicators)
            var rectangles = FindVisualChildren<Microsoft.UI.Xaml.Shapes.Rectangle>(presenter).ToList();
            foreach (var rect in rectangles)
            {
                var width = rect.ActualWidth;
                var height = rect.ActualHeight;
                if ((width > 0 && width < 8 && height > 20) ||
                    (width > 0 && width < 10))
                {
                    // Force the color by clearing any bindings and setting directly
                    rect.ClearValue(Microsoft.UI.Xaml.Shapes.Rectangle.FillProperty);
                    rect.Fill = accentBrush;
                    rect.ClearValue(Microsoft.UI.Xaml.Shapes.Rectangle.StrokeProperty);
                    rect.Stroke = accentBrush;
                }
            }
        }
        catch
        {
            // Ignore errors in visual tree traversal
        }
    }
    
    private void UpdateAllSelectionIndicators()
    {
        // Update selection indicator color for all ListViewItems
        if (DetectedBcdsList != null)
        {
            for (int i = 0; i < DetectedBcdsList.Items.Count; i++)
            {
                var container = DetectedBcdsList.ContainerFromIndex(i) as Microsoft.UI.Xaml.Controls.ListViewItem;
                if (container != null)
                {
                    UpdateSelectionIndicatorColor(container);
                }
            }
        }
    }
    
    private void DetectedBcdsList_SelectionChanged(object sender, Microsoft.UI.Xaml.Controls.SelectionChangedEventArgs e)
    {
        // Show buttons for selected item, hide for deselected items
        foreach (var item in e.RemovedItems)
        {
            if (item is DetectedBcdItem)
            {
                // Find the ListViewItem container and hide its buttons
                var listViewItem = DetectedBcdsList.ContainerFromItem(item) as Microsoft.UI.Xaml.Controls.ListViewItem;
                if (listViewItem != null)
                {
                    var grid = FindVisualChildByName<Grid>(listViewItem);
                    if (grid != null)
                    {
                        var actionButtons = FindVisualChild<StackPanel>(grid, "ItemActionButtons");
                        if (actionButtons != null)
                        {
                            actionButtons.Visibility = Visibility.Collapsed;
                        }
                    }
                    // Update selection indicator color when selection changes
                    UpdateSelectionIndicatorColor(listViewItem);
                }
            }
        }
        
        foreach (var item in e.AddedItems)
        {
            if (item is DetectedBcdItem)
            {
                // Find the ListViewItem container and show its buttons
                var listViewItem = DetectedBcdsList.ContainerFromItem(item) as Microsoft.UI.Xaml.Controls.ListViewItem;
                if (listViewItem != null)
                {
                    var grid = FindVisualChildByName<Grid>(listViewItem);
                    if (grid != null)
                    {
                        var actionButtons = FindVisualChild<StackPanel>(grid, "ItemActionButtons");
                        if (actionButtons != null)
                        {
                            actionButtons.Visibility = Visibility.Visible;
                        }
                    }
                    // Update selection indicator color when selection changes - update multiple times
                    UpdateSelectionIndicatorColor(listViewItem);
                    _ = DispatcherQueue.GetForCurrentThread().TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.High, () =>
                    {
                        UpdateSelectionIndicatorColor(listViewItem);
                        // Update again after a slightly longer delay
                        _ = DispatcherQueue.GetForCurrentThread().TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
                        {
                            UpdateSelectionIndicatorColor(listViewItem);
                        });
                    });
                }
            }
        }
    }
    
    private static T? FindVisualParent<T>(Microsoft.UI.Xaml.DependencyObject child) where T : Microsoft.UI.Xaml.DependencyObject
    {
        var parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(child);
        if (parent == null)
            return null;
        
        if (parent is T t)
            return t;
        
        return FindVisualParent<T>(parent);
    }

    private void ItemBackupButton_Click(object sender, RoutedEventArgs e)
    {
        // Get the selected item from the ListView
        var button = sender as Button;
        if (button?.DataContext is DetectedBcdItem item)
        {
            // TODO: Implement backup for this specific BCD
            var logger = LoggingService.Instance;
            logger.LogInfo($"Backup clicked for: {item.FullPath}");
        }
    }

    private void ItemRestoreButton_Click(object sender, RoutedEventArgs e)
    {
        // Get the selected item from the ListView
        var button = sender as Button;
        if (button?.DataContext is DetectedBcdItem item)
        {
            // TODO: Implement restore for this specific BCD
            var logger = LoggingService.Instance;
            logger.LogInfo($"Restore clicked for: {item.FullPath}");
        }
    }

    /// <summary>
    /// Returns true if the BCD path is from Windows installation media (mounted ISO/DVD).
    /// Paths under \Windows\Boot\DVD\ or containing \Boot\DVD\ are setup media and must be excluded
    /// so we don't show them as editable system BCDs or misattribute them to the system drive.
    /// </summary>
    private static bool IsInstallationMediaBcdPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        // Normalize for comparison (forward slashes possible in some APIs)
        var normalized = path.Replace('/', '\\');
        return normalized.IndexOf(@"\DVD\", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsExcludedDriveType(string path)
    {
        var logger = LoggingService.Instance;
        try
        {
            // First, try to check via Win32_Volume using the volume GUID (most reliable for volume GUID paths)
            if (path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
            {
                // Extract volume GUID from path
                var end = path.IndexOf('}', 10);
                if (end > 10)
                {
                    var volumeGuid = path.Substring(4, end - 3); // Extract "Volume{guid}"
                    var deviceId = $@"\\?\{volumeGuid}";
                    
                    logger.LogDebug($"IsExcludedDriveType: Checking volume GUID: {deviceId}");
                    
                    // Query all volumes and match by DeviceID (more reliable than WHERE clause with special chars)
                    try
                    {
                        using var allVols = new ManagementObjectSearcher("SELECT DeviceID, DriveType, DriveLetter, Label FROM Win32_Volume");
                        var volumes = allVols.Get();
                        int volumeCount = 0;
                        bool found = false;
                        
                        foreach (ManagementBaseObject vol in volumes)
                        {
                            volumeCount++;
                            var volDeviceId = vol["DeviceID"]?.ToString();
                            logger.LogDebug($"IsExcludedDriveType: Checking volume {volumeCount}: DeviceID='{volDeviceId}'");
                            
                            // WMI DeviceID may have trailing backslash and quotes, normalize both for comparison
                            var normalizedVolDeviceId = volDeviceId?.Trim().TrimEnd('\\').Trim('\'') ?? string.Empty;
                            var normalizedDeviceId = deviceId.Trim().TrimEnd('\\').Trim('\'');
                            
                            if (string.Equals(normalizedVolDeviceId, normalizedDeviceId, StringComparison.OrdinalIgnoreCase))
                            {
                                found = true;
                                var driveType = vol["DriveType"];
                                var volDriveLetter = vol["DriveLetter"]?.ToString();
                                var label = vol["Label"]?.ToString();
                                
                                logger.LogDebug($"IsExcludedDriveType: Found matching volume! DeviceID='{volDeviceId}', DriveType={driveType}, DriveLetter='{volDriveLetter}', Label='{label}'");
                                
                                if (driveType != null)
                                {
                                    var type = Convert.ToUInt32(driveType);
                                    logger.LogDebug($"IsExcludedDriveType: Volume {deviceId} has DriveType: {type}, DriveLetter: {volDriveLetter}, Label: {label}");
                                    
                                    // DriveType 4 = Network drive, 5 = CD-ROM, 6 = RAM disk
                                    // Exclude these as they are read-only or non-writable
                                    if (type == 4 || type == 5 || type == 6)
                                    {
                                        var typeName = type == 4 ? "Network" : type == 5 ? "CD-ROM" : "RAM disk";
                                        logger.LogInfo($"IsExcludedDriveType: Detected excluded drive type ({typeName}): {deviceId} (Label: {label})");
                                        return true;
                                    }
                                    else
                                    {
                                        logger.LogDebug($"IsExcludedDriveType: Volume {deviceId} is NOT excluded (DriveType: {type})");
                                    }
                                }
                                else
                                {
                                    logger.LogWarning($"IsExcludedDriveType: Volume {deviceId} found but DriveType is null");
                                }
                                break;
                            }
                        }
                        
                        if (!found)
                        {
                            logger.LogWarning($"IsExcludedDriveType: Volume {deviceId} NOT FOUND in {volumeCount} volumes queried");
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning($"IsExcludedDriveType: Error querying Win32_Volume: {ex.Message}");
                        logger.LogWarning($"IsExcludedDriveType: Exception details: {ex}");
                    }
                }
            }
            
            // Extract drive letter from path for fallback check
            string? driveLetter = null;
            
            if (path.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase))
            {
                // Try to get drive letter from volume GUID
                var sb = new StringBuilder(512);
                if (Services.Native.GetVolumePathNameW(path, sb, (uint)sb.Capacity))
                {
                    var mount = sb.ToString().TrimEnd('\\', '/');
                    logger.LogDebug($"IsCdRomDrive: Got mount point '{mount}' from volume GUID path");
                    if (mount.Length >= 2 && mount[1] == ':')
                    {
                        driveLetter = mount.Substring(0, 2);
                    }
                }
                else
                {
                    logger.LogDebug($"IsCdRomDrive: GetVolumePathNameW failed for volume GUID path");
                }
            }
            else
            {
                // Extract drive letter from regular path
                var fullPath = System.IO.Path.GetFullPath(path);
                if (fullPath.Length >= 2 && fullPath[1] == ':')
                {
                    driveLetter = fullPath.Substring(0, 2);
                }
            }
            
            if (!string.IsNullOrEmpty(driveLetter))
            {
                logger.LogDebug($"IsExcludedDriveType: Checking drive letter: {driveLetter}");
                
                // Use WMI Win32_LogicalDisk to check drive type (more reliable than DriveInfo)
                // DriveType 4 = Network, 5 = CD-ROM, 6 = RAM disk
                try
                {
                    using var searcher = new ManagementObjectSearcher($"SELECT DriveType FROM Win32_LogicalDisk WHERE DeviceID = '{driveLetter}'");
                    foreach (ManagementBaseObject disk in searcher.Get())
                    {
                        var driveType = disk["DriveType"];
                        if (driveType != null)
                        {
                            var type = Convert.ToUInt32(driveType);
                            logger.LogDebug($"IsExcludedDriveType: Drive {driveLetter} has DriveType: {type}");
                            
                            // DriveType 4 = Network drive, 5 = CD-ROM, 6 = RAM disk
                            if (type == 4 || type == 5 || type == 6)
                            {
                                var typeName = type == 4 ? "Network" : type == 5 ? "CD-ROM" : "RAM disk";
                                logger.LogInfo($"IsExcludedDriveType: Detected excluded drive type ({typeName}): {driveLetter}");
                                return true;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning($"IsExcludedDriveType: Error querying WMI for drive {driveLetter}: {ex.Message}");
                }
                
                // Fallback to DriveInfo if WMI fails
                try
                {
                    var driveInfo = new System.IO.DriveInfo(driveLetter);
                    var driveType = driveInfo.DriveType;
                    var isExcluded = driveType == System.IO.DriveType.CDRom || 
                                    driveType == System.IO.DriveType.Network || 
                                    driveType == System.IO.DriveType.Ram;
                    logger.LogDebug($"IsExcludedDriveType: DriveInfo fallback for {driveLetter}: DriveType={driveType}, Excluded={isExcluded}");
                    return isExcluded;
                }
                catch (Exception ex)
                {
                    logger.LogWarning($"IsExcludedDriveType: Error using DriveInfo for {driveLetter}: {ex.Message}");
                }
            }
            else
            {
                logger.LogDebug($"IsExcludedDriveType: Could not extract drive letter from path: {path}");
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning($"IsExcludedDriveType: Exception checking path {path}: {ex.Message}");
        }
        
        return false;
    }

    private static T? FindVisualChild<T>(DependencyObject parent, string name) where T : DependencyObject
    {
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T t && (child as Microsoft.UI.Xaml.FrameworkElement)?.Name == name)
                return t;
            
            var childOfChild = FindVisualChild<T>(child, name);
            if (childOfChild != null)
                return childOfChild;
        }
        return null;
    }
    
    private static T? FindVisualChildByName<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T t)
                return t;
            
            var childOfChild = FindVisualChildByName<T>(child);
            if (childOfChild != null)
                return childOfChild;
        }
        return null;
    }
}

public sealed class DetectedBcdItem
{
    public string FullPath { get; }
    public string DisplayPath { get; }

    public DetectedBcdItem(string fullPath, string fileName, DUMB.Services.Models.BcdDriveInfo? driveInfo)
    {
        FullPath = fullPath;
        DisplayPath = driveInfo != null ? driveInfo.Summary : fileName;
    }
}