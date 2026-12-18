using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace AgentAssistant;

/// <summary>Transparent, topmost, borderless window with the character and balloon, anchored at its bottom-right corner.</summary>
public sealed class OverlayWindow : Window
{
    private readonly Grid _balloonHost;
    private readonly TextBlock _kindText, _titleText, _messageText, _footerText;
    private readonly Border _kindBadge;
    private readonly WrapPanel _actions;
    private readonly ContentControl _characterHost;
    private readonly LayoutTransformControl _scaleHost;
    private readonly ScaleTransform _scale = new(1, 1);
    private double _scaleValue = 1;
    private readonly TranslateTransform _bounce = new();
    private readonly RotateTransform _wiggle = new();
    private ICharacter? _character;
    private PixelPoint _anchor; // bottom right (screen pixels)
    private bool _anchorReady;
    private bool _repositioning;

    public event Action? BalloonClicked;
    public event Action? DragFinished;
    public event Action<string[]>? FilesDropped;
    /// <summary>Raised when the size is changed with Ctrl (Cmd) + wheel. The argument is the new scale.</summary>
    public event Action<double>? ScaleWheel;
    public Func<IEnumerable<Control>>? BuildContextMenu;

    public PixelPoint Anchor => _anchor;

    private static readonly IBrush BalloonBg = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xE1));
    private static readonly IBrush BalloonBorder = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));

    public OverlayWindow(PixelPoint? anchor)
    {
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Agent Assistant";

        // ---- Balloon ----
        _kindText = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        _kindBadge = new Border
        {
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 1, 6, 1),
            Child = _kindText,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 4),
        };
        _titleText = new TextBlock
        {
            FontSize = 13, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)), Margin = new Thickness(0, 0, 0, 3),
        };
        _messageText = new TextBlock
        {
            FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 190, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)), LineHeight = 18,
        };
        _actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
        _footerText = new TextBlock
        {
            FontSize = 10.5, Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x66)), Margin = new Thickness(0, 6, 0, 0),
        };
        var stack = new StackPanel();
        stack.Children.Add(_kindBadge);
        stack.Children.Add(_titleText);
        stack.Children.Add(_messageText);
        stack.Children.Add(_actions);
        stack.Children.Add(_footerText);

        var balloon = new Border
        {
            Background = BalloonBg,
            BorderBrush = BalloonBorder,
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            Width = 300,
            Child = stack,
            Cursor = new Cursor(StandardCursorType.Hand),
            BoxShadow = BoxShadows.Parse("0 2 10 0 #4D000000"),
        };
        var tail = new Path
        {
            Data = Geometry.Parse("M 0,0 L 22,0 L 30,20 Z"),
            Fill = BalloonBg,
            Stroke = BalloonBorder,
            StrokeThickness = 1.2,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 70, -19),
        };
        var tailCover = new Rectangle
        {
            Fill = BalloonBg, Width = 20, Height = 3,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 79, 0.6),
        };
        _balloonHost = new Grid { Margin = new Thickness(8, 8, 8, 20), IsVisible = false };
        _balloonHost.Children.Add(balloon);
        _balloonHost.Children.Add(tail);
        _balloonHost.Children.Add(tailCover);
        _balloonHost.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left || e.Handled) return;
            e.Handled = true;
            BalloonClicked?.Invoke();
        };

        // ---- Character ----
        _characterHost = new ContentControl
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 8, 4),
            Cursor = new Cursor(StandardCursorType.SizeAll),
            Background = Brushes.Transparent,
            RenderTransformOrigin = new RelativePoint(0.5, 1.0, RelativeUnit.Relative),
        };
        var tg = new TransformGroup();
        tg.Children.Add(_wiggle);
        tg.Children.Add(_bounce);
        _characterHost.RenderTransform = tg;
        _characterHost.PointerPressed += OnCharacterPointerPressed;
        _characterHost.PointerWheelChanged += (_, e) =>
        {
            bool mod = OperatingSystem.IsMacOS() ? e.KeyModifiers.HasFlag(KeyModifiers.Meta) : e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if (!mod || e.Delta.Y == 0) return;
            e.Handled = true;
            var next = Math.Clamp(Math.Round((_scaleValue + (e.Delta.Y > 0 ? 0.1 : -0.1)) * 10) / 10, AppConfig.MinScale, AppConfig.MaxScale);
            if (Math.Abs(next - _scaleValue) < 0.001) return;
            SetScale(next);
            ScaleWheel?.Invoke(next);
        };
        _scaleHost = new LayoutTransformControl { LayoutTransform = _scale };

        var menu = new ContextMenu();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            if (BuildContextMenu != null)
                foreach (var item in BuildContextMenu()) menu.Items.Add(item);
        };
        _characterHost.ContextMenu = menu;

        // Top padding so the bounce is not clipped
        var root = new StackPanel { Background = Brushes.Transparent, Margin = new Thickness(0, 28, 0, 0) };
        root.Children.Add(_balloonHost);
        root.Children.Add(_characterHost);
        Content = root;

        if (anchor is PixelPoint a) { _anchor = a; _anchorReady = true; }

        // Dropping .acs files on the character imports them
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToArray();
            if (files is { Length: > 0 }) FilesDropped?.Invoke(files);
            e.Handled = true;
        });

        Opened += (_, _) =>
        {
            Platform.ConfigureOverlay(this);
            Reposition();
        };
        PositionChanged += (_, _) =>
        {
            if (_repositioning || !IsVisible) return;
            // The user moved the window: update the anchor
            var s = ClientSize * DesktopScaling;
            _anchor = new PixelPoint(Position.X + (int)Math.Round(s.Width), Position.Y + (int)Math.Round(s.Height));
            DragFinished?.Invoke();
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty) Reposition();
    }

    public void SetCharacter(ICharacter character)
    {
        _character?.Stop();
        _character = character;
        _scaleHost.Child = character.Visual;
        _characterHost.Content = _scaleHost;
        character.OnScaleChanged(_scaleValue);
    }

    public double CharacterScale => _scaleValue;

    public void SetScale(double scale)
    {
        _scaleValue = scale;
        _scale.ScaleX = _scale.ScaleY = scale;
        _character?.OnScaleChanged(scale);
    }

    /// <summary>Moves a saved anchor that is off screen to the bottom right of the primary work area.</summary>
    public void EnsureAnchor()
    {
        var screens = Screens.All;
        bool visible = _anchorReady && screens.Any(sc =>
            sc.WorkingArea.Contains(new PixelPoint(_anchor.X - 40, _anchor.Y - 40)));
        if (!visible)
        {
            var wa = (Screens.Primary ?? screens.FirstOrDefault())?.WorkingArea ?? new PixelRect(0, 0, 1280, 800);
            var scale = (Screens.Primary ?? screens.FirstOrDefault())?.Scaling ?? 1.0;
            _anchor = new PixelPoint(wa.Right - (int)(16 * scale), wa.Bottom - (int)(8 * scale));
            _anchorReady = true;
        }
    }

    private void Reposition()
    {
        if (!_anchorReady) EnsureAnchor();
        var s = ClientSize * DesktopScaling;
        var target = new PixelPoint(_anchor.X - (int)Math.Round(s.Width), _anchor.Y - (int)Math.Round(s.Height));
        if (target == Position) return;
        _repositioning = true;
        try { Position = target; }
        finally { _repositioning = false; }
    }

    private void OnCharacterPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        if (!p.Properties.IsLeftButtonPressed || e.ClickCount >= 2) return;
        BeginMoveDrag(e);
    }

    public void ShowNotification(AgentNotification n, int pending)
    {
        var color = KindColor(n.Kind);
        var agent = SourceLabel(n.Source);
        _kindText.Text = $"{agent} · {KindLabel(n.Kind)}";
        _kindBadge.Background = new SolidColorBrush(color);
        // Hook notifications come without title/message: generate them in the current language
        _titleText.Text = string.IsNullOrWhiteSpace(n.Title) ? L.T("title." + NormKind(n.Kind), agent) : n.Title;
        _messageText.Text = string.IsNullOrWhiteSpace(n.Message)
            ? L.T(n.Kind == "done" ? "msg.done" : "msg.default") : n.Message;

        _actions.Children.Clear();
        if (n.Actions is { Count: > 0 })
        {
            foreach (var (btnLabel, act) in n.Actions)
            {
                var btn = new Button
                {
                    Content = btnLabel, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3, 10, 4),
                    FontSize = 12, Cursor = new Cursor(StandardCursorType.Hand),
                };
                btn.Click += (_, e) => { e.Handled = true; act(); };
                _actions.Children.Add(btn);
            }
            _actions.IsVisible = true;
        }
        else _actions.IsVisible = false;

        var footer = $"{n.Received:HH:mm:ss}";
        if (!string.IsNullOrEmpty(n.Project)) footer += $" · {n.Project}";
        footer += " · " + (pending > 1 ? L.T("footer.more", pending - 1) : L.T("footer.dismiss"));
        _footerText.Text = footer;
        _balloonHost.IsVisible = true;
        _character?.SetState(n.Kind == "done" ? "done" : "alert");
        BringToFront();
    }

    public void ShowIdle()
    {
        _balloonHost.IsVisible = false;
        _character?.SetState("idle");
    }

    public void BringToFront()
    {
        if (!IsVisible) Show();
        Topmost = false;
        Topmost = true;
    }

    /// <summary>Grabs attention. Uses the character's own animation (GetAttention etc.) when it has one.</summary>
    public void Attention(bool nag)
    {
        if (_character is { HandlesAttention: true })
        {
            if (nag) _character.Attention(); // on the first alert SetState already played it
            return;
        }
        Tween.Run((this, "bounce"), TimeSpan.FromMilliseconds(900), new double[] { 0, -26, 0, -14, 0, -6, 0 }, v => _bounce.Y = v);
        Tween.Run((this, "wiggle"), TimeSpan.FromMilliseconds(900), new double[] { 0, -9, 8, -6, 5, -3, 0 }, v => _wiggle.Angle = v, ease: false);
    }

    private static string SourceLabel(string source) => source.ToLowerInvariant() switch
    {
        "claude" => "Claude",
        "codex" => "Codex",
        Controller.AppSource => "Agent Assistant",
        "" => L.T("agent.default"),
        _ => source,
    };

    private static readonly string[] Kinds = { "permission", "request", "question", "idle", "done", "error", "info" };
    private static string NormKind(string kind) => Array.IndexOf(Kinds, kind) >= 0 ? kind : "info";
    private static string KindLabel(string kind) => L.T("kind." + NormKind(kind));

    private static Color KindColor(string kind) => kind switch
    {
        "permission" => Color.FromRgb(0xD9, 0x48, 0x0F),
        "request" => Color.FromRgb(0x1C, 0x6E, 0xD6),
        "question" => Color.FromRgb(0x7B, 0x3F, 0xC4),
        "idle" => Color.FromRgb(0x5A, 0x6B, 0x80),
        "done" => Color.FromRgb(0x2F, 0x9E, 0x44),
        "error" => Color.FromRgb(0xC9, 0x2A, 0x2A),
        _ => Color.FromRgb(0x6B, 0x6B, 0x6B),
    };
}
