using System.Text.Json;
using PlainDesk;

internal static partial class Program
{
    private static void CheckPreferences(string? capture)
    {
        DesktopPreferences? saved = null;
        bool layoutOpened = false;
        using var settings = new PreferencesDialog(new DesktopPreferences(DisplayId: "disconnected-screen"), DisplayTarget.List(),
            updated => saved = updated, () => layoutOpened = true)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60)
        };
        settings.Show();
        settings.ClientSize = new Size(SettingsChrome.Scale(settings, 1000), SettingsChrome.Scale(settings, 586));
        Application.DoEvents();
        CheckPage("显示与区域", 5);
        var monitor = Descendants(settings).OfType<SettingsComboBox>().Single(box => box.AccessibleName == "显示器");
        Require(monitor.SelectedItem?.ToString()?.Contains("未连接") == true, "preserve the disconnected monitor choice");
        monitor.Focus();
        monitor.DroppedDown = true;
        Require(monitor.DroppedDown && monitor.Items.Count > 1, "the dark selector still opens the native list");
        CheckDarkSurface(monitor, monitor.Width - SettingsChrome.Scale(monitor, 5));
        monitor.DroppedDown = false;
        Capture("display");
        Click(settings, "阅读与排版");
        CheckPage("阅读与排版", 3);
        var size = Descendants(settings).OfType<NumericUpDown>().Single(field => field.AccessibleName == "正文字号（pt）");
        size.Value = 16;
        Descendants(settings).OfType<WorkspaceToggle>().Single().Checked = false;
        Descendants(settings).OfType<ComboBox>().Single(box => box.AccessibleName == "Tab 宽度").SelectedIndex = 4;
        var preview = Descendants(settings).OfType<SettingsPreview>().Single(control => control.Visible);
        Require(preview.AccessibleDescription?.Contains("16 pt") == true && preview.AccessibleDescription.Contains("Tab 6 格"),
            "reading preview follows font size and indentation before saving");
        Capture("reading");
        Click(settings, "分屏布局");
        Require(layoutOpened && saved is null, "open split settings without writing the preference draft");
        Click(settings, "显示与区域");
        Descendants(settings).OfType<ComboBox>().Single(box => box.AccessibleName == "常用条目区域").SelectedIndex = 1;
        Require(Descendants(settings).OfType<SettingsPreview>().Single(control => control.Visible)
            .AccessibleDescription?.Contains("左侧") == true, "show the pending desktop layout in the preview");
        using var largeFont = new Font(settings.Font.FontFamily, settings.Font.SizeInPoints * 1.5f);
        settings.Font = largeFont;
        settings.ClientSize = new Size(560, 320);
        CheckPage("显示与区域", 5);
        Click(settings, "阅读与排版");
        CheckPage("阅读与排版", 3);
        Require(size.Value == 16 && saved is null, "switching pages preserves unsaved settings");
        Click(settings, "应用");
        Require(saved is { TextSize: 160, TabWidth: 6, Wrap: false, Reference: ReferencePlacement.Left, DisplayId: "disconnected-screen" },
            "apply settings from both pages in one save");

        void CheckPage(string title, int count)
        {
            Application.DoEvents();
            var table = Descendants(settings).OfType<TableLayoutPanel>().Single(control => control.Visible);
            var labels = table.Controls.OfType<Label>().ToArray();
            Require(table.AccessibleName == title + "设置项" && labels.Length == count &&
                labels.All(label => label.Height >= label.GetPreferredSize(Size.Empty).Height &&
                label.Right < table.Width && label.Bottom <= table.Height) &&
                labels.OrderBy(label => label.Top).Zip(labels.OrderBy(label => label.Top).Skip(1))
                    .All(pair => pair.First.Bottom <= pair.Second.Top),
                "all setting labels fit without overlapping at the current font size");
            var footer = Descendants(settings).OfType<Button>().Single(button => button.Text == "应用").Parent!;
            var viewport = Descendants(settings).OfType<Panel>().Single(control => control.AccessibleName == "设置内容");
            Require(settings.ClientRectangle.Contains(footer.Bounds) && viewport.Bottom <= footer.Top && saved is null,
                "settings actions stay visible below the scrollable fields without committing anything");
            foreach (SettingsComboBox box in Descendants(table).OfType<SettingsComboBox>())
                CheckDarkSurface(box, box.Width - SettingsChrome.Scale(box, 5));
            foreach (SettingsNumberInput field in Descendants(table).OfType<SettingsNumberInput>())
                CheckDarkSurface(field.Controls.Cast<Control>().Single(control => control is not TextBox), 1);
        }

        void Capture(string page)
        {
            if (capture is not null)
                CaptureSettingsWindow(settings, Path.ChangeExtension(capture, $".settings-{page}.png"));
        }
        Console.WriteLine("PASS settings navigation, dark native fields, live previews, larger fonts, fixed footer and staged apply");
    }

    private static void CheckDarkSurface(Control control, int x)
    {
        using var image = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(image, control.ClientRectangle);
        Color surface = image.GetPixel(x, control.Height / 4);
        Require(Math.Max(surface.R, Math.Max(surface.G, surface.B)) < 160, "settings control chrome stays dark");
    }

    private static void CaptureSettingsWindow(Form window, string path)
    {
        using var image = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(image, new Rectangle(Point.Empty, window.Size));
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void CheckExtensions(string directory)
    {
        var catalog = new ExtensionCatalog(directory);
        string package = Path.Combine(directory, "reference-card.json");
        var manifest = new ExtensionManifest(1, "test-reference", "文字扩展", "text-region", "第一行\n第二行");
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        File.WriteAllText(package, JsonSerializer.Serialize(manifest, json));
        catalog.Install(package);
        Require(catalog.Read().Active.SequenceEqual([manifest]), "install and load a read-only text extension");
        Expect<InvalidDataException>(() => catalog.Install(package));

        var installed = catalog.Read().Installed.Single();
        catalog.SetEnabled(installed, false);
        Require(catalog.Read().Active.Length == 0, "disable an extension without losing its manifest");
        catalog.SetEnabled(catalog.Read().Installed.Single(), true);
        string damaged = Path.Combine(directory, "extensions", "extension-invalid.json");
        File.WriteAllText(damaged, "{ invalid");
        var inventory = catalog.Read();
        Require(inventory.Errors.Length == 1 && inventory.Active.SequenceEqual([manifest]), "isolate the invalid extension");

        using var region = new ReferenceRegion(_ => { });
        region.ShowMemos([Memo.Create("Core memo")], []);
        region.ShowExtensions(inventory.Active);
        var text = Descendants(region).OfType<TextBox>().Single();
        Require(text.ReadOnly && Normalize(text.Text) == manifest.Text, "render extension content as a read-only region");
        catalog.Uninstall(inventory.Installed.Single());
        Require(catalog.Read().Installed.Length == 0 && catalog.Read().Errors.Length == 1, "uninstall the intended extension only");
        File.WriteAllText(package, JsonSerializer.Serialize(manifest with { ApiVersion = 999 }, json));
        Expect<InvalidDataException>(() => catalog.Install(package));

        string? chosen = null;
        ExtensionManifest[] visible = [];
        using var manager = new ExtensionManager(catalog, active => visible = active, _ => chosen)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60)
        };
        manager.Show();
        Application.DoEvents();
        using var repaint = new FullPaintObserver(manager);
        var list = Descendants(manager).OfType<ListBox>().Single();
        ClickWithoutFlash("安装 JSON 扩展");
        Require(list.Items.Count == 0, "canceling the extension picker does not change the inventory");
        chosen = package;
        ClickWithoutFlash("安装 JSON 扩展");
        Require(visible.Length == 0 && list.Items.Count == 0, "reject an invalid package through the install button");
        File.WriteAllText(package, JsonSerializer.Serialize(manifest, json));
        ClickWithoutFlash("安装 JSON 扩展");
        Require(visible.SequenceEqual([manifest]) && list.Items.Count == 1, "install through the extension manager");
        list.SelectedIndex = 0;
        var toggle = Descendants(manager).OfType<Button>().Single(button => button.Text == "停用");
        int enableTransitions = 0;
        toggle.EnabledChanged += (_, _) => enableTransitions++;
        ClickWithoutFlash("停用");
        Require(visible.Length == 0 && toggle.Enabled && enableTransitions == 0, "disable without a transient disabled button");
        ClickWithoutFlash("启用");
        Require(visible.SequenceEqual([manifest]) && toggle.Enabled && enableTransitions == 0, "enable without a transient disabled button");
        ClickWithoutFlash("卸载");
        Require(visible.Length == 0 && list.Items.Count == 0, "uninstall through the extension manager");
        Console.WriteLine("PASS extension actions, invalid packages, and read-only extension display without whole-dialog repaint");

        void ClickWithoutFlash(string text)
        {
            Application.DoEvents();
            int before = repaint.Count;
            Click(manager, text);
            Application.DoEvents();
            Require(repaint.Count == before, $"no whole-dialog repaint during {text}");
        }
    }
}
