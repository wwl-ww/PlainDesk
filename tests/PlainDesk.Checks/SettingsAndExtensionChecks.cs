using System.Text.Json;
using PlainDesk;

internal static partial class Program
{
    private static void CheckPreferences()
    {
        DesktopPreferences? saved = null;
        using var settings = new PreferencesDialog(new DesktopPreferences(), DisplayTarget.List(), updated => saved = updated)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(Screen.AllScreens.Max(screen => screen.Bounds.Right) + 120, 60)
        };
        settings.Show();
        using var largeFont = new Font(settings.Font.FontFamily, settings.Font.SizeInPoints * 1.5f);
        CheckLabels();
        settings.Font = largeFont;
        settings.ClientSize = new Size(settings.ClientSize.Width, 290);
        CheckLabels();

        void CheckLabels()
        {
            var table = Descendants(settings).OfType<TableLayoutPanel>().Single();
            var labels = table.Controls.OfType<Label>().ToArray();
            Require(labels.Length == 8 && labels.All(label => label.Height >= label.GetPreferredSize(Size.Empty).Height &&
                label.Right < table.Width && label.Bottom <= table.Height) &&
                labels.Zip(labels.Skip(1)).All(pair => pair.First.Bottom <= pair.Second.Top),
                "all setting labels fit without overlapping at the current font size");
            var footer = Descendants(settings).OfType<Button>().Single(button => button.Text == "应用").Parent!;
            Require(settings.ClientRectangle.Contains(footer.Bounds) && table.Parent!.Bottom <= footer.Top && saved is null,
                "settings actions stay visible below the scrollable fields without committing anything");
        }
        Console.WriteLine("PASS settings labels, larger fonts and a fixed footer in short windows");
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
