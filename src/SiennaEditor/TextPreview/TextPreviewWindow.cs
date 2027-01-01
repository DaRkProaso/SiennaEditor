using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad;
using SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.Chronicle;
using SiennaEditor.TextPreview.Profiles.Inazuma.VictoryRoad.InMatch;

namespace SiennaEditor;

internal sealed class TextPreviewWindow : Window
{
    internal const double SecondsPerUnit = 0.008;
    private VictoryRoadNames? names;
    private CancellationTokenSource? loadingNames;
    private string? documentLocale;
    private (string[] Folders, string Locale, string? RomanizedLocale, bool UseEnglishFallback, string? SearchLocale)? namesRequest;
    private string renderedBody = "";
    private string renderedSpeaker = "";
    internal Task NamesLoading { get; private set; } = Task.CompletedTask;
    private readonly ChroniclePreviewCanvas canvas = new();
    private readonly InMatchPreviewCanvas matchCanvas = new();
    private readonly TextBox speaker = new();
    private readonly TextBox input = new() { AcceptsReturn = true, MinHeight = 96, MaxHeight = 144, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox profiles = new() { SelectedIndex = 0 };
    private readonly Button animate = new();
    private readonly Button save = new() { IsVisible = false };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Stopwatch elapsed = new();
    private readonly Stopwatch backgroundTime = new();
    private readonly Stopwatch sincePaint = new();
    private readonly DispatcherTimer timer = new();
    private CancellationTokenSource? loading;
    private ChronicleAssets? assets;
    private ChronicleTextEffects? effects;
    private InMatchAssets? matchAssets;
    private InMatchRenderer? matchRenderer;
    private InMatchPortraits? portraits;
    private CharacterModelLoader? characterModels;
    private readonly Button side = new();
    private IDisposable? sideBinding;
    private bool showsRival;
    private readonly Button previousVersion = new() { Content = "◂" };
    private readonly Button nextVersion = new() { Content = "▸" };
    private readonly TextBlock versionNumber = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel versionRow = new() { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
    private readonly CheckBox worn = new() { IsVisible = false };
    private readonly CheckBox keeper = new() { IsVisible = false };
    private IReadOnlyList<CharacterVersion> versions = [];
    private int version;
    private readonly Button previousKit = new() { Content = "◂" };
    private readonly Button nextKit = new() { Content = "▸" };
    private readonly TextBlock kitName = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel kitRow = new() { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
    private StackPanel? characterRow;
    private int kit;
    private bool choosingKit;
    private CancellationTokenSource? loadingPortraits;
    private uint? character;
    private int requestedProfile;
    private ChronicleLayout? bodyLayout;
    private ChronicleLine? nameLayout;
    private string? fieldText;
    private string freeTextDraft = "";
    private string documentFont = "font_def";
    private string font = "font_def";
    private int visibleUnits;
    private double widthRate;
    private bool pendingPaint;
    private bool startOnNextPaint;
    private bool alwaysOnTop;
    private double presentedBackgroundTime;
    private string? statusKey;
    private IDisposable? statusBinding;
    internal int RenderFps { get; private set; }
    private bool textLayerDirty;
    private bool closed;
    private bool isFreeText = true;
    private PreviewDumpSettings? requested;
    internal Action? Connect { get; set; }
    internal Func<string, Task<bool>>? SaveField { get; set; }
    internal Task Loading { get; private set; } = Task.CompletedTask;
    internal Task PortraitsLoading { get; private set; } = Task.CompletedTask;
    internal bool IsReady => assets is not null || matchAssets is not null;
    private bool UsesInMatchProfile => profiles.SelectedIndex == 1;
    internal string Speaker { get => speaker.Text ?? ""; set => speaker.Text = value; }

    public TextPreviewWindow(int renderFps = PreviewDumpSettings.DefaultRenderFps)
    {
        Title = "TextPreview";
        Width = 984;
        MinWidth = 430;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        BindText(profiles, AutomationProperties.NameProperty, "Ui.Profile");
        BindText(speaker, AutomationProperties.NameProperty, "Ui.Speaker");
        BindText(input, AutomationProperties.NameProperty, "Ui.PreviewText");
        foreach (string nameKey in (ReadOnlySpan<string>)[ChronicleProfile.NameKey, InMatchProfile.NameKey])
        {
            var profile = new ComboBoxItem();
            BindText(profile, ContentControl.ContentProperty, nameKey);
            profiles.Items.Add(profile);
        }
        profiles.SelectedIndex = 0;
        profiles.SelectionChanged += (_, _) =>
        {
            if (profiles.SelectedIndex >= 0) UpdateText();
        };
        RenderFps = renderFps;
        BindText(animate, ContentControl.ContentProperty, "Ui.TypewriteText");

        animate.Click += (_, _) => StartAnimation();
        ShowSide(rival: false);
        side.Click += (_, _) => ShowSide(!showsRival);
        versionRow.Children.AddRange([previousVersion, versionNumber, nextVersion]);
        BindText(previousVersion, AutomationProperties.NameProperty, "Ui.PreviousVersion");
        BindText(previousVersion, ToolTip.TipProperty, "Ui.PreviousVersion");
        BindText(nextVersion, AutomationProperties.NameProperty, "Ui.NextVersion");
        BindText(nextVersion, ToolTip.TipProperty, "Ui.NextVersion");
        kitRow.Children.AddRange([previousKit, kitName, nextKit]);
        BindText(previousKit, AutomationProperties.NameProperty, "Ui.PreviousUniform");
        BindText(previousKit, ToolTip.TipProperty, "Ui.PreviousUniform");
        BindText(nextKit, AutomationProperties.NameProperty, "Ui.NextUniform");
        BindText(nextKit, ToolTip.TipProperty, "Ui.NextUniform");
        previousKit.Click += (_, _) => ShowKit(-1);
        nextKit.Click += (_, _) => ShowKit(1);
        BindText(worn, ContentControl.ContentProperty, "Ui.WornUniform");
        previousVersion.Click += (_, _) => ShowVersion(-1);
        nextVersion.Click += (_, _) => ShowVersion(1);
        worn.IsCheckedChanged += (_, _) => ReloadPortraits();
        BindText(keeper, ContentControl.ContentProperty, "Ui.KeeperUniform");
        keeper.IsCheckedChanged += (_, _) => ReloadPortraits();
        BindText(save, ContentControl.ContentProperty, "Ui.Save");
        save.Click += async (_, _) =>
        {
            if (SaveField is not { } saveValue) return;
            save.IsEnabled = false;
            try
            {
                if (!await saveValue(input.Text ?? "")) SetStatus("Ui.CouldNotSavePreviewField");
                else Relayout();
            }
            finally
            {
                save.IsEnabled = true;
            }
        };
        input.TextChanged += (_, _) => UpdateText();
        speaker.TextChanged += (_, _) => UpdateText();
        timer.Tick += (_, _) => RenderFrame();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty || change.Property == IsVisibleProperty)
                RenderFrame();
        };
        var activation = IsActiveProperty.Changed.AddClassHandler<Window>((_, _) =>
        {
            if (alwaysOnTop) Dispatcher.UIThread.Post(UpdateTopmost);
        });
        Closed += (_, _) =>
        {
            closed = true;
            activation.Dispose();
            statusBinding?.Dispose();
            sideBinding?.Dispose();
            loading?.Cancel();
            loadingNames?.Cancel();
            ClearAssets();
            ClearPortraits();
        };
    }

    internal void SetPreferences(PreviewDumpSettings settings)
    {
        alwaysOnTop = settings.AlwaysOnTop;
        if (requested is not null)
            requested = requested with { RenderFps = settings.RenderFps, AlwaysOnTop = settings.AlwaysOnTop };
        UpdateTopmost();
        bool rateChanged = RenderFps != settings.RenderFps;
        RenderFps = settings.RenderFps;
        if (rateChanged && timer.IsEnabled) ScheduleTick();
    }

    private void UpdateTopmost()
    {
        if (closed) return;
        Topmost = IsReady && alwaysOnTop &&
            Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
            desktop.Windows.Any(window => window.IsActive);
    }

    public void SetSource(bool freeText, string? text, string fontName, PreviewDumpSettings settings, bool newField = false, string? language = null)
    {
        SetPreferences(settings);
        bool changingMode = isFreeText != freeText;
        if (changingMode && isFreeText) freeTextDraft = input.Text ?? "";
        isFreeText = freeText;
        documentFont = fontName;
        documentLocale = language;
        save.IsVisible = !freeText;
        if (freeText && changingMode)
            input.Text = freeTextDraft;
        else if (!freeText && (changingMode || newField))
        {
            fieldText = text;
            input.Text = text ?? "";
        }
        else if (!freeText)
            SyncFieldText(text);
        RefreshNames(settings);
        RefreshFont(settings);
    }

    public void UpdateResources(PreviewDumpSettings settings)
    {
        SetPreferences(settings);
        RefreshNames(settings);
        RefreshFont(settings);
    }

    private void RefreshNames(PreviewDumpSettings settings)
    {
        string uiLocale = UiText.CurrentLanguage.Code == "es-ES" ? "es" : "en";
        string internationalLocale = documentLocale switch
        {
            null => ChronicleProfile.LanguageForCulture(UiText.SystemCulture),
            "ja" => uiLocale,
            _ => documentLocale
        };
        bool useJapanese = settings.NameStyle == PreviewNameStyle.Japanese;
        string locale = useJapanese ? "ja" : internationalLocale;
        string? romanizedLocale = useJapanese && documentLocale != "ja" && internationalLocale != "ja" ? internationalLocale : null;
        bool useEnglishFallback = documentLocale is null && !useJapanese && locale != "en";
        string? searchLocale = UsesInMatchProfile ? internationalLocale : null;
        if (namesRequest is { } prior && prior.Locale == locale && prior.RomanizedLocale == romanizedLocale &&
            prior.UseEnglishFallback == useEnglishFallback && prior.SearchLocale == searchLocale && prior.Folders.SequenceEqual(settings.Folders))
            return;

        loadingNames?.Cancel();
        names = null;
        namesRequest = null;
        NamesLoading = Task.CompletedTask;
        if (settings.IsEmpty || input.Text?.Contains('<') != true && speaker.Text?.Contains('<') != true &&
            (searchLocale is null || string.IsNullOrWhiteSpace(speaker.Text)))
            return;

        namesRequest = (settings.Folders, locale, romanizedLocale, useEnglishFallback, searchLocale);
        NamesLoading = LoadNamesAsync(settings, locale, romanizedLocale, useEnglishFallback, searchLocale);
    }

    private async Task LoadNamesAsync(PreviewDumpSettings settings, string locale, string? romanizedLocale, bool useEnglishFallback,
        string? searchLocale)
    {
        using var request = new CancellationTokenSource();
        loadingNames = request;
        try
        {
            VictoryRoadNames? loaded = await Task.Run(() =>
                VictoryRoadNames.Load(settings, locale, request.Token, romanizedLocale, searchLocale) ??
                (useEnglishFallback ? VictoryRoadNames.Load(settings, "en", request.Token, searchLocale: searchLocale) : null),
                request.Token);
            if (closed || request.IsCancellationRequested) return;
            names = loaded;
            if (requested is { } current) RefreshFont(current);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or FormatException or OverflowException or KeyNotFoundException)
        {
            Trace.WriteLine(error);
        }
        finally
        {
            if (ReferenceEquals(loadingNames, request)) loadingNames = null;
        }
    }

    private string EffectiveFont() =>
        documentFont == "font_def" && (ChronicleFont.HasJapaneseReading(renderedBody) || ChronicleFont.HasJapaneseReading(renderedSpeaker))
            ? "font_ja"
            : documentFont;

    private void RefreshFont(PreviewDumpSettings settings)
    {
        renderedBody = names?.Expand(input.Text ?? "") ?? input.Text ?? "";
        renderedSpeaker = names?.Expand(speaker.Text ?? "") ?? speaker.Text ?? "";
        string effectiveFont = EffectiveFont();
        bool sameFolders = requested is not null && requested.Folders.SequenceEqual(settings.Folders);
        requested = settings;
        if (!sameFolders)
        {
            ClearPortraits();
            characterModels = null;
        }
        if (sameFolders && font == effectiveFont && requestedProfile == profiles.SelectedIndex)
        {
            Relayout();
            return;
        }

        font = effectiveFont;
        requestedProfile = profiles.SelectedIndex;
        bool keepEditor = sameFolders && Content is StackPanel panel && panel.Children.Contains(input);
        Loading = ReloadAsync(settings, keepEditor);
    }

    private void UpdateText()
    {
        if (requested is not { } settings) return;
        RefreshNames(settings);
        RefreshFont(settings);
    }

    public void UpdateField(string? text)
    {
        if (isFreeText || fieldText == text) return;
        SyncFieldText(text);
        UpdateText();
    }

    private void SyncFieldText(string? text)
    {
        bool followsField = (input.Text ?? "") == (fieldText ?? "");
        fieldText = text;
        if (followsField) input.Text = text ?? "";
    }

    private async Task ReloadAsync(PreviewDumpSettings settings, bool keepEditor)
    {
        loading?.Cancel();
        if (!keepEditor) ClearAssets();
        if (settings.IsEmpty)
        {
            ShowConnection();
            return;
        }
        using var request = new CancellationTokenSource();
        loading = request;
        if (!keepEditor) ShowConnection("Ui.LoadingPreview", connecting: true);
        try
        {
            string fontName = font;
            bool inMatch = UsesInMatchProfile;
            IDisposable loaded = inMatch
                ? await Task.Run(() => InMatchAssets.Load(settings, fontName, request.Token), request.Token)
                : await Task.Run(() => ChronicleAssets.Load(settings, fontName, request.Token), request.Token);
            if (closed || request.IsCancellationRequested)
            {
                loaded.Dispose();
                return;
            }
            if (keepEditor) ClearAssets();
            if (loaded is InMatchAssets match)
            {
                matchAssets = match;
                matchRenderer = new(match);
            }
            else if (loaded is ChronicleAssets chronicle)
            {
                assets = chronicle;
                effects = new(chronicle.Font, chronicle.Atlas);
                canvas.ShowBackground(new ChronicleBackdropView(chronicle.Background));
                using var cursorPng = new MemoryStream(chronicle.Cursor, writable: false);
                canvas.ShowCursor(new Bitmap(cursorPng));
            }
            Control shown = inMatch ? matchCanvas : canvas;
            side.IsVisible = inMatch;
            UpdateVersionControls();
            if (!keepEditor) ShowEditor(shown);
            else if (Content is StackPanel editor && !ReferenceEquals(editor.Children[0], shown)) editor.Children[0] = shown;
            UpdateTopmost();
            presentedBackgroundTime = 0;
            Relayout();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (request.IsCancellationRequested) return;
            Trace.WriteLine(error);
            ClearAssets();
            if (keepEditor)
                SetStatus("Ui.CouldNotLoadTheGameResources");
            else
                ShowConnection("Ui.CouldNotLoadTheGameResources");
        }
        finally
        {
            if (ReferenceEquals(loading, request)) loading = null;
        }
    }

    private void ShowConnection(string key = "Ui.ConnectTheDumpToUseThisProfile", bool connecting = false)
    {
        DetachEditorControls();
        var connect = new Button { HorizontalAlignment = HorizontalAlignment.Center };
        BindText(connect, ContentControl.ContentProperty, "Ui.Connect");
        var message = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        BindText(message, TextBlock.TextProperty, key, ChronicleProfile.Game);
        connect.Click += (_, _) => Connect?.Invoke();
        Content = new StackPanel
        {
            Margin = new Thickness(24), Spacing = 12,
            Children =
            {
                message, connect
            }
        };
        connect.IsVisible = !connecting;
    }

    private void DetachEditorControls()
    {
        if (Content is StackPanel existing)
        {
            foreach (var row in existing.Children.OfType<Panel>()) row.Children.Clear();
            existing.Children.Clear();
        }
    }

    private void ShowEditor(Control shown)
    {
        DetachEditorControls();
        var row = new Grid { ColumnDefinitions = new("Auto,Auto,Auto,*"), ColumnSpacing = 8 };
        var profileLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        BindText(profileLabel, TextBlock.TextProperty, "Ui.Profile");
        Add(row, profileLabel, 0);
        Add(row, profiles, 1);
        var speakerLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        BindText(speakerLabel, TextBlock.TextProperty, "Ui.Speaker");
        Add(row, speakerLabel, 2);
        Add(row, speaker, 3);
        characterRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { versionRow, kitRow, keeper, worn } };
        UpdateVersionControls();
        Content = new StackPanel
        {
            Margin = new Thickness(12), Spacing = 8,
            Children =
            {
                shown, row, input,
                characterRow,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { side, animate, save } },
                status
            }
        };
    }

    private static void Add(Grid grid, Control item, int column)
    {
        Grid.SetColumn(item, column);
        grid.Children.Add(item);
    }

    private void Relayout()
    {
        StopAnimation();
        if ((matchAssets?.Font ?? assets?.Font) is not { } currentFont) return;
        bodyLayout = currentFont.Layout(renderedBody);
        var name = currentFont.Layout(renderedSpeaker, reserveRubyWidth: false);
        nameLayout = name.Lines[0];
        textLayerDirty = true;
        visibleUnits = bodyLayout.Count;
        widthRate = ChroniclePreviewCanvas.WidthRate(bodyLayout, currentFont.HorizontalScale);
        animate.IsEnabled = visibleUnits > 0;
        SetStatus(bodyLayout.Missing.Count + name.Missing.Count > 0 ? "Ui.SomeCharactersAreMissingFromTheFont" : null);
        if (matchAssets is not null) RefreshPortraits();
        QueuePaint();
    }

    /// <summary>The player's team speaks from the left and the rival from the right.</summary>
    private void ShowSide(bool rival)
    {
        showsRival = rival;
        sideBinding?.Dispose();
        sideBinding = BindText(side, ContentControl.ContentProperty, rival ? "Ui.RightSide" : "Ui.LeftSide");
        if (matchRenderer is null) return;
        textLayerDirty = true;
        QueuePaint();
    }

    private void RefreshPortraits()
    {
        // Until the names are read, the character cannot be told apart from an unknown one.
        if (requested is not { } settings || !NamesLoading.IsCompleted && names is null) return;
        uint? next = names?.Character(speaker.Text ?? "");
        if (next == character) return;
        ClearPortraits();
        character = next;
        if (next is { } id) PortraitsLoading = LoadPortraitsAsync(characterModels ??= new(settings), names!.Namesakes(id));
    }

    private async Task LoadPortraitsAsync(CharacterModelLoader models, IReadOnlyList<uint> namesakes)
    {
        loadingPortraits?.Cancel();
        using var request = new CancellationTokenSource();
        loadingPortraits = request;
        var token = request.Token;
        InMatchPortraits? loaded = null;
        try
        {
            if (versions.Count == 0)
            {
                var found = await Task.Run(() => models.Versions(namesakes, token), token);
                if (closed || request.IsCancellationRequested) return;
                versions = found;
                if (found.Count > 0) ChooseDefaultKit();
            }
            UpdateVersionControls();
            if (versions.Count > 0)
            {
                var shown = versions[version].Kits[kit].Look(keeper.IsChecked == true);
                bool isWorn = worn.IsChecked == true;
                loaded = await Task.Run(async () => await models.Load(shown, isWorn, token) is { } model
                    ? new InMatchPortraits(
                        CharacterPortrait.Render(model, InMatchProfile.PortraitSize, facesLeft: false, token),
                        CharacterPortrait.Render(model, InMatchProfile.PortraitSize, facesLeft: true, token))
                    : null, token);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error)
        {
            // The text can still be checked without its character.
            Trace.WriteLine(error);
        }
        finally
        {
            if (ReferenceEquals(loadingPortraits, request)) loadingPortraits = null;
        }

        if (closed || request.IsCancellationRequested)
        {
            loaded?.Dispose();
            return;
        }
        portraits?.Dispose();
        portraits = loaded;
        textLayerDirty = true;
        QueuePaint();
    }

    private void ShowVersion(int step)
    {
        if (versions.Count == 0) return;
        version = (version + step + versions.Count) % versions.Count;
        ChooseDefaultKit();
        ReloadPortraits();
    }

    private void ChooseDefaultKit()
    {
        kit = versions[version].FirstKit;
        // The caller draws the character once with everything chosen.
        choosingKit = true;
        keeper.IsChecked = versions[version].IsKeeper;
        choosingKit = false;
    }

    private void ShowKit(int step)
    {
        if (versions.Count == 0) return;
        int count = versions[version].Kits.Count;
        kit = (kit + step + count) % count;
        ReloadPortraits();
    }

    private void ReloadPortraits()
    {
        if (!choosingKit && characterModels is { } models && versions.Count > 0)
            PortraitsLoading = LoadPortraitsAsync(models, []);
    }

    private void UpdateVersionControls()
    {
        versionRow.IsVisible = UsesInMatchProfile && versions.Count > 1;
        versionNumber.Text = $"{version + 1} / {versions.Count}";
        var kits = versions.Count > 0 ? versions[version].Kits : [];
        var current = kits.Count > 0 ? kits[kit] : null;
        kitRow.IsVisible = UsesInMatchProfile && kits.Count > 1;
        if (current is not null)
            kitName.Text = names?.Uniform(current.Id) ?? names?.Team(current.Team) ?? current.Code ?? Translate("Ui.DefaultUniform");
        if (current?.Look(keeper.IsChecked == true).IsSecond == true) kitName.Text += $" ({Translate("Ui.SecondUniform")})";
        keeper.IsVisible = UsesInMatchProfile && current is not null && current.Fielder != current.Keeper;
        worn.IsVisible = UsesInMatchProfile && current?.Look(keeper.IsChecked == true).HasWornCopy == true;
        characterRow?.IsVisible = versionRow.IsVisible || kitRow.IsVisible || keeper.IsVisible || worn.IsVisible;
    }

    private void ClearPortraits()
    {
        loadingPortraits?.Cancel();
        portraits?.Dispose();
        portraits = null;
        character = null;
        versions = [];
        version = 0;
        kit = 0;
        UpdateVersionControls();
    }

    private void SetStatus(string? key)
    {
        if (key == statusKey) return;
        statusKey = key;
        statusBinding?.Dispose();
        statusBinding = key is null ? null : BindText(status, TextBlock.TextProperty, key);
        status.IsVisible = key is not null;
    }

    internal void StartAnimation()
    {
        if (bodyLayout is not { Count: > 0 } || !IsReady) return;
        if (elapsed.IsRunning || startOnNextPaint)
        {
            StopAnimation();
            visibleUnits = bodyLayout.Count;
            QueuePaint();
            return;
        }
        visibleUnits = 0;
        startOnNextPaint = true;
        QueuePaint();
    }

    internal static int VisibleAtFrame(double seconds, int fps, int total)
    {
        double frame = Math.Floor(seconds * fps);
        return (int)Math.Min(total, Math.Floor(frame / (fps * SecondsPerUnit)));
    }

    private TimeSpan FramePeriod => TimeSpan.FromSeconds(1d / RenderFps);

    private void QueuePaint()
    {
        pendingPaint = true;
        RenderFrame();
    }

    private void RenderFrame()
    {
        if (!IsReady || !IsVisible || WindowState == WindowState.Minimized)
        {
            backgroundTime.Stop();
            elapsed.Stop();
            timer.Stop();
            return;
        }

        backgroundTime.Start();
        if (elapsed.ElapsedTicks != 0) elapsed.Start();
        if (!sincePaint.IsRunning || sincePaint.Elapsed >= FramePeriod)
        {
            sincePaint.Restart();
            presentedBackgroundTime = Math.Floor(backgroundTime.Elapsed.TotalSeconds * RenderFps) / RenderFps;
            canvas.SetBackgroundTime(presentedBackgroundTime);
            if (elapsed.IsRunning && bodyLayout is { } layout)
            {
                int next = VisibleAtFrame(elapsed.Elapsed.TotalSeconds, RenderFps, layout.Count);
                pendingPaint |= next != visibleUnits;
                visibleUnits = next;
                if (next == layout.Count) elapsed.Reset();
            }

            if (pendingPaint)
            {
                Paint();
                pendingPaint = false;
                if (startOnNextPaint)
                {
                    startOnNextPaint = false;
                    elapsed.Restart();
                }
            }
        }

        ScheduleTick();
    }

    private void ScheduleTick()
    {
        TimeSpan remaining = FramePeriod - sincePaint.Elapsed;
        timer.Interval = remaining > TimeSpan.Zero ? remaining : TimeSpan.FromMilliseconds(1);
        timer.Start();
    }

    private void Paint()
    {
        if (matchRenderer is not null && bodyLayout is not null && nameLayout is not null)
        {
            matchCanvas.Show(matchRenderer.Render(bodyLayout, nameLayout, visibleUnits, portraits, showsRival));
            textLayerDirty = false;
            return;
        }
        if (effects is null || assets is null || bodyLayout is null || nameLayout is null) return;
        double origin = ChroniclePreviewCanvas.TextOrigin(widthRate);
        if (textLayerDirty)
        {
            canvas.ShowText(effects.Render(bodyLayout, nameLayout, bodyLayout.Count, origin));
            textLayerDirty = false;
        }
        canvas.ShowReveal(bodyLayout, origin, assets.Font.HorizontalScale, visibleUnits);
        canvas.SetCursorBounds(visibleUnits > 0 && visibleUnits == bodyLayout.Count
            ? ChroniclePreviewCanvas.ConfirmationBounds(bodyLayout.Lines.Count, widthRate)
            : null);
    }

    private void StopAnimation()
    {
        elapsed.Reset();
        startOnNextPaint = false;
        pendingPaint = false;
    }

    private void ClearAssets()
    {
        StopAnimation();
        timer.Stop();
        backgroundTime.Reset();
        sincePaint.Reset();
        Topmost = false;
        canvas.ShowText(null);
        canvas.ShowBackground(null);
        canvas.ShowCursor(null);
        effects?.Dispose();
        effects = null;
        assets?.Dispose();
        assets = null;
        matchCanvas.Show(null);
        matchRenderer?.Dispose();
        matchRenderer = null;
        matchAssets?.Dispose();
        matchAssets = null;
        bodyLayout = null;
        nameLayout = null;
    }
}
