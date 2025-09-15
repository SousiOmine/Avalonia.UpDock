using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.UpDock.Controls;

namespace Avalonia.UpDock.Serialization;

// Serializable layout models
public class DockSpaceLayout
{
    public List<DockChildLayout> Children { get; set; } = new();
    public List<FloatingWindowLayout> FloatingWindows { get; set; } = new();
}

public class DockChildLayout
{
    // "Left", "Right", "Top", "Bottom" or null for Fill
    public string? Dock { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public ControlLayout Control { get; set; } = new();
}

public class ControlLayout
{
    public SplitLayout? Split { get; set; }
    public TabSetLayout? Tabs { get; set; }
}

public class SplitLayout
{
    public string Orientation { get; set; } = nameof(global::Avalonia.Layout.Orientation.Horizontal);
    public List<int> Fractions { get; set; } = new();
    public List<ControlLayout> Children { get; set; } = new();
}

public class TabSetLayout
{
    public List<TabLayout> Tabs { get; set; } = new();
    public int SelectedIndex { get; set; }
}

public class TabLayout
{
    public string Id { get; set; } = string.Empty;
    public bool Closable { get; set; } = true;
}

public class FloatingWindowLayout
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public TabSetLayout Tabs { get; set; } = new();
}

public static class DockLayoutSerializer
{
    // Capture current layout tree from a DockSpacePanel
    public static DockSpaceLayout Capture(DockSpacePanel root, Func<TabItem, string> idSelector)
    {
        if (root is null) throw new ArgumentNullException(nameof(root));
        if (idSelector is null) throw new ArgumentNullException(nameof(idSelector));

        var layout = new DockSpaceLayout();

        for (int i = 0; i < root.Children.Count; i++)
        {
            var child = root.Children[i];
            string? dockStr = i == root.Children.Count - 1 ? null : DockPanel.GetDock(child).ToString();

            var childLayout = new DockChildLayout
            {
                Dock = dockStr,
                Control = CaptureControl(child, idSelector)
            };

            if (dockStr is nameof(Dock.Left) or nameof(Dock.Right))
            {
                childLayout.Width = child.Bounds.Width;
            }
            else if (dockStr is nameof(Dock.Top) or nameof(Dock.Bottom))
            {
                childLayout.Height = child.Bounds.Height;
            }

            layout.Children.Add(childLayout);
        }

        // Capture floating windows owned by the host window
        if (TopLevel.GetTopLevel(root) is Window host)
        {
            foreach (var win in Avalonia.UpDock.DockableTabWindow.GetOpenWindows(host))
            {
                // Try to find a TabControl inside the window
                var tabs = new List<TabLayout>();
                if (win.Content is Panel p)
                {
                    var tc = p.Children.OfType<TabControl>().FirstOrDefault();
                    if (tc != null)
                    {
                        foreach (var item in tc.Items)
                        {
                            if (item is not TabItem ti) continue;
                            var id = idSelector(ti);
                            if (!string.IsNullOrWhiteSpace(id))
                                tabs.Add(new TabLayout { Id = id, Closable = ti is ClosableTabItem });
                        }
                    }
                }

                if (tabs.Count > 0)
                {
                    layout.FloatingWindows.Add(new FloatingWindowLayout
                    {
                        X = win.Position.X,
                        Y = win.Position.Y,
                        Width = win.Width,
                        Height = win.Height,
                        Tabs = new TabSetLayout { Tabs = tabs, SelectedIndex = 0 }
                    });
                }
            }
        }

        return layout;
    }

    private static ControlLayout CaptureControl(Control control, Func<TabItem, string> idSelector)
    {
        if (control is SplitPanel split)
        {
            var sl = new SplitLayout
            {
                Orientation = split.Orientation.ToString(),
                Fractions = Enumerable.Range(0, split.Fractions.Count).Select(i => split.Fractions[i]).ToList()
            };

            for (int i = 0; i < split.Fractions.Count; i++)
            {
                var slotChild = split.GetControlAtSlot(new Index(i));
                if (slotChild is null)
                {
                    // keep placeholder with an empty TabSet to maintain count
                    sl.Children.Add(new ControlLayout { Tabs = new TabSetLayout { Tabs = new List<TabLayout>() } });
                }
                else
                {
                    sl.Children.Add(CaptureControl(slotChild, idSelector));
                }
            }

            return new ControlLayout { Split = sl };
        }
        else if (control is TabControl tc)
        {
            var tabs = new List<TabLayout>(tc.Items.Count);
            foreach (var item in tc.Items)
            {
                if (item is not TabItem ti) continue;
                string id = idSelector(ti);
                if (string.IsNullOrWhiteSpace(id))
                    continue;

                tabs.Add(new TabLayout
                {
                    Id = id,
                    Closable = ti is ClosableTabItem
                });
            }

            return new ControlLayout
            {
                Tabs = new TabSetLayout
                {
                    Tabs = tabs,
                    SelectedIndex = tc.SelectedIndex
                }
            };
        }
        else
        {
            // Fallback: wrap unknown control into a TabControl with a single tab id from type name
            var id = control.GetType().Name;
            var tab = new TabLayout { Id = id, Closable = false };
            return new ControlLayout { Tabs = new TabSetLayout { Tabs = new List<TabLayout> { tab }, SelectedIndex = 0 } };
        }
    }

    // Apply a saved layout to a DockSpacePanel, rebuilding the controls
    public static void Apply(DockSpacePanel root, DockSpaceLayout layout, Func<TabLayout, TabItem> tabFactory)
    {
        Apply(TopLevel.GetTopLevel(root) as Window, root, layout, tabFactory);
    }

    // Overload that can restore floating windows as well
    public static void Apply(Window? hostWindow, DockSpacePanel root, DockSpaceLayout layout, Func<TabLayout, TabItem> tabFactory)
    {
        if (root is null) throw new ArgumentNullException(nameof(root));
        if (layout is null) throw new ArgumentNullException(nameof(layout));
        if (tabFactory is null) throw new ArgumentNullException(nameof(tabFactory));

        // Close any existing floating windows owned by this host before applying
        // a new layout to avoid leaving previously detached windows around.
        if (hostWindow != null)
        {
            var open = Avalonia.UpDock.DockableTabWindow.GetOpenWindows(hostWindow).ToArray();
            foreach (var w in open)
            {
                // Retrieve the tab item to ensure the window can close even if the tab
                // is not a ClosableTabItem (OnClosing would otherwise cancel).
                ((Avalonia.UpDock.IDraggedOutTabHolder)w).RetrieveTabItem();
            }
        }

        root.Children.Clear();

        foreach (var child in layout.Children)
        {
            var control = BuildControl(child.Control, tabFactory);

            if (!string.IsNullOrEmpty(child.Dock))
            {
                var dock = Enum.Parse<Dock>(child.Dock!, ignoreCase: true);
                control.SetValue(DockPanel.DockProperty, dock);
                if (dock is Dock.Left or Dock.Right && child.Width.HasValue)
                    control.Width = child.Width.Value;
                if (dock is Dock.Top or Dock.Bottom && child.Height.HasValue)
                    control.Height = child.Height.Value;
            }

            root.Children.Add(control);
        }

        if (hostWindow != null && layout.FloatingWindows != null)
        {
            foreach (var fw in layout.FloatingWindows)
            {
                var allTabs = fw.Tabs?.Tabs ?? new List<TabLayout>();
                if (allTabs.Count == 0) continue;

                var firstTab = allTabs[0];
                var tabItem = tabFactory(firstTab);
                // When restoring a floating window from layout, honor the saved size exactly.
                // Pass a zero desired content size so the DockableTabWindow's initial
                // LayoutUpdated sizing logic does not inflate the window, and force
                // SizeToContent to Manual to avoid automatic content sizing.
                var window = new Avalonia.UpDock.DockableTabWindow(tabItem, new Size(0, 0))
                {
                    Width = fw.Width > 0 ? fw.Width : 400,
                    Height = fw.Height > 0 ? fw.Height : 300,
                    SizeToContent = SizeToContent.Manual,
                    Position = new PixelPoint(fw.X, fw.Y),
                    DataContext = hostWindow.DataContext
                };
                window.Show(hostWindow);

                // Add any additional tabs if present
                if (allTabs.Count > 1 && window.Content is Panel p)
                {
                    var tc = p.Children.OfType<TabControl>().FirstOrDefault();
                    if (tc != null)
                    {
                        foreach (var extra in allTabs.Skip(1))
                            tc.Items.Add(tabFactory(extra));
                    }
                }
            }
        }
    }

    private static Control BuildControl(ControlLayout layout, Func<TabLayout, TabItem> tabFactory)
    {
        if (layout.Split is not null)
        {
            var s = layout.Split;
            var panel = new SplitPanel
            {
                Orientation = Enum.Parse<Orientation>(s.Orientation, ignoreCase: true),
                Fractions = new SplitFractions(s.Fractions?.ToArray() ?? Array.Empty<int>())
            };

            if (s.Children != null)
            {
                foreach (var child in s.Children)
                {
                    var c = BuildControl(child, tabFactory);
                    panel.Children.Add(c);
                }
            }

            return panel;
        }

        var tabSet = layout.Tabs ?? new TabSetLayout();
        var rtc = new RearrangeTabControl();

        foreach (var tab in tabSet.Tabs)
        {
            var ti = tabFactory(tab);
            rtc.Items.Add(ti);
        }

        rtc.SelectedIndex = Math.Clamp(tabSet.SelectedIndex, 0, Math.Max(0, rtc.Items.Count - 1));
        return rtc;
    }

    public static string ToJson(DockSpaceLayout layout, bool indented = true)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = indented,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        return JsonSerializer.Serialize(layout, options);
    }

    public static DockSpaceLayout FromJson(string json)
    {
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };
        var model = JsonSerializer.Deserialize<DockSpaceLayout>(json, options);
        if (model == null) throw new InvalidOperationException("Failed to parse layout JSON");
        return model;
    }
}
