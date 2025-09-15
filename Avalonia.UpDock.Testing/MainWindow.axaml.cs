using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.UpDock.Controls;
using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Avalonia.UpDock.Serialization;

namespace Avalonia.UpDock.Testing;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private async void OnSaveLayoutClick(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)!.StorageProvider;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save layout",
            DefaultExtension = "json",
            SuggestedFileName = "layout.json",
            ShowOverwritePrompt = true
        });

        if (file is null) return;

        var model = DockLayoutSerializer.Capture(DockRoot, DefaultIdSelector);
        var json = DockLayoutSerializer.ToJson(model, indented: true);

        await using var stream = await file.OpenWriteAsync();
        using var writer = new StreamWriter(stream);
        await writer.WriteAsync(json);
    }

    private async void OnLoadLayoutClick(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)!.StorageProvider;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load layout",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } }
        });

        var file = files.Count > 0 ? files[0] : null;
        if (file is null) return;

        await using var stream = await file.OpenReadAsync();
        using var reader = new StreamReader(stream);
        var json = await reader.ReadToEndAsync();
        var model = DockLayoutSerializer.FromJson(json);

        DockLayoutSerializer.Apply(this, DockRoot, model, CreateTabFromLayout);
    }

    private static string DefaultIdSelector(TabItem ti)
    {
        // Prefer Tag if available, fallback to Header text
        return ti.Tag as string ?? ti.Header?.ToString() ?? string.Empty;
    }

    private TabItem CreateTabFromLayout(TabLayout layout)
    {
        // Special-case: Unclosable demo tab
        if (layout.Id == "Tab 2.1 (unclosable)")
        {
            var ti = new ClosableTabItem { Header = layout.Id };
            ti.Closing += UnclosableTab_Closing;
            ti.Content = new StackPanel
            {
                Margin = new Thickness(5),
                Children =
                {
                    new TextBlock { Text = "This is tab 2.1 content" },
                    new TextBlock { Opacity = 0.5, Text = "This tab will REFUSE to close" }
                }
            };
            return ti;
        }

        // Default behavior: recreate a simple tab using the ID as header
        if (layout.Closable)
        {
            return new ClosableTabItem
            {
                Header = layout.Id,
                Content = new TextBlock { Margin = new Thickness(5), Text = $"This is {layout.Id} content" }
            };
        }

        return new TabItem
        {
            Header = layout.Id,
            Content = new TextBlock { Margin = new Thickness(5), Text = $"This is {layout.Id} content" }
        };
    }

    private void UnclosableTab_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;

        var popup = new MessagePopup("You can't close this tab.\nMaybe there's unsaved work or something idk")
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        popup.ShowDialog(this);
    }
}

public class MessagePopup : Window
{
    public MessagePopup(string message)
    {
        SizeToContent = SizeToContent.WidthAndHeight;

        var panel = new StackPanel() { Spacing = 10, Margin = new Thickness(10) };

        var okButton = new Button() { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right };

        okButton.Click += (s, e) => Close();

        panel.Children.Add(new TextBlock() { Text = message});
        panel.Children.Add(okButton);

        Content = panel;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Enter)
            Close();
    }
}
