#nullable enable

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Interview;

internal sealed partial class MainWindow
{
    static readonly IBrush CanvasColor = Brush.Parse("#111821");
    static readonly IBrush Tile = Brush.Parse("#23303F");
    static readonly IBrush TextColor = Brush.Parse("#F2F6FB");
    static readonly IBrush Secondary = Brush.Parse("#B8C9DF");
    static readonly IBrush Caption = Brush.Parse("#96AFC7");
    static readonly IBrush Mint = Brush.Parse("#81E8CF");
    static readonly IBrush Primary = Brush.Parse("#6FE4C1");
    static readonly IBrush PrimaryInk = Brush.Parse("#08261F");
    static readonly IBrush Selected = Brush.Parse("#294D4C");
    static readonly IBrush Amber = Brush.Parse("#FFD48D");
    static readonly IBrush PauseColor = Brush.Parse("#473A2B");
    static readonly IBrush Peach = Brush.Parse("#FFBFA9");

    readonly Button language = ActionButton("Language", quiet: true);
    readonly Button pin = ActionButton("Pin", quiet: true);
    readonly Button smaller = ActionButton("Smaller", 14, quiet: true);
    readonly Button larger = ActionButton("Larger", 14, quiet: true);
    readonly TextBlock questionTitle = Label("QuestionTitle", 12, Caption, bold: true);
    readonly TextBlock question = Label("Question", 17, Brush.Parse("#DCE6F3"));
    readonly TextBlock answerTitle = Label("AnswerTitle", 12, Mint, bold: true);
    readonly TextBlock answer = Label("Answer", 22, TextColor);
    readonly ScrollViewer questionScroll = Scroller("QScroll");
    readonly ScrollViewer answerScroll = Scroller("AScroll");
    readonly Button clear = ActionButton("Clear", 12, quiet: true);
    readonly Button detail = ActionButton("Detail");
    readonly Button filter = ActionButton("Filter");
    readonly Button micOff = ActionButton("MicOff");
    readonly Button micKey = ActionButton("MicKey");
    readonly Button micAuto = ActionButton("MicAuto");
    readonly TextBlock voiceLabel = Label("VoiceLabel", 13, Secondary, bold: true);
    readonly TextBlock micState = Label("MicState", 13, Secondary);
    readonly TextBlock voiceHint = Label("VoiceHint", 12, Amber);
    readonly Ellipse dot = new() { Name = "Dot", Width = 8, Height = 8 };
    readonly TextBlock status = Label("Status", 14, TextColor, bold: true);
    readonly TextBlock timer = Label("Timer", 13, Secondary);
    readonly TextBlock source = Label("Source", 13, Secondary);
    const double MeterWidth = 92;
    readonly Border meter = new()
    {
        Name = "Meter", Width = 0, Background = Primary,
        CornerRadius = new(3), HorizontalAlignment = HorizontalAlignment.Left
    };

    readonly TextBlock keyLabel = Label("KeyLabel", 13, Secondary, bold: true);
    readonly TextBox apiKey = new()
    {
        Name = "ApiKey", PasswordChar = '●', IsUndoEnabled = false, AcceptsReturn = false,
        Background = CanvasColor, Foreground = TextColor, BorderBrush = Brush.Parse("#465B72"),
        CornerRadius = new(6), FontSize = 13, Padding = new(10, 5),
        VerticalContentAlignment = VerticalAlignment.Center
    };
    readonly TextBlock keyHint = Label("KeyHint", 13, Caption);
    readonly Button keyToggle = ActionButton("KeyToggle");
    readonly TextBlock terms = Label("Terms", 13, TextColor);
    readonly CheckBox consent = new() { Name = "Consent", IsChecked = false };
    readonly StackPanel setup = new() { Name = "Setup", Spacing = 3 };
    readonly Button start = ActionButton("Start", 16);
    readonly Button pause = ActionButton("Pause", 15);
    readonly Button test = ActionButton("Test", 14);
    readonly Button model = ActionButton("Model");
    readonly TextBlock result = Label("Result", 13, Brush.Parse("#BFE0FF"));
    readonly TextBlock info = Label("Info", 12, Secondary);

    static TextBlock Label(string name, double size, IBrush color, bool bold = false) => new()
    {
        Name = name, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    static Button ActionButton(string name, double size = 13, bool quiet = false) => new()
    {
        Name = name, FontSize = size, FontWeight = FontWeight.SemiBold,
        Background = quiet ? Brushes.Transparent : Tile, Foreground = quiet ? Secondary : TextColor,
        BorderThickness = new(0), CornerRadius = new(8), Padding = new(10, 5),
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        Cursor = new Cursor(StandardCursorType.Hand)
    };

    static ScrollViewer Scroller(string name) => new()
    {
        Name = name, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalContentAlignment = VerticalAlignment.Top
    };

    static Path LineIcon(string data, IBrush color, double stroke) => new()
    {
        Data = Geometry.Parse(data), Stroke = color, StrokeThickness = stroke,
        StrokeLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center
    };

    static Grid Row(string columns, double gap, params Control[] children)
    {
        var row = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = gap };
        for (int i = 0; i < children.Length; i++)
        {
            Grid.SetColumn(children[i], i);
            row.Children.Add(children[i]);
        }
        return row;
    }

    Control Header()
    {
        var logo = LineIcon("M2,10 L2,14 M8,5 L8,19 M14,1 L14,23 M20,7 L20,17 M26,10 L26,14", Primary, 3);
        var brand = Label("Brand", 16, TextColor, bold: true);
        brand.Text = "Interview Assistant";
        var version = Label("Version", 13, Secondary);
        version.Text = "1.5.0 preview";
        var divider = new Border { Width = 1, Height = 16, Background = Brush.Parse("#384554"), Margin = new(6, 0) };
        language.Foreground = Mint;
        smaller.Content = "A−";
        larger.Content = "A+";
        var title = Row("Auto,Auto,*", 10, logo, brand, version);
        var header = Row("*,Auto,Auto,Auto,Auto,Auto", 1, title, language, pin, divider, smaller, larger);
        header.Margin = new(0, 10);
        return header;
    }

    Control QuestionBox()
    {
        questionScroll.MaxHeight = 70;
        questionScroll.Content = question;
        question.Margin = new(0, 0, 10, 0);
        return new Border
        {
            Background = Brush.Parse("#1C2836"), CornerRadius = new(11), Padding = new(16, 11, 16, 13),
            Child = new StackPanel { Spacing = 4, Children = { questionTitle, questionScroll } }
        };
    }

    Control AnswerBox()
    {
        detail.Foreground = Brush.Parse("#C4D8FF");
        filter.Foreground = Mint;
        var toolbar = Row("*,Auto,Auto,Auto", 6, answerTitle, clear, detail, filter);
        answerScroll.Content = answer;
        answer.VerticalAlignment = VerticalAlignment.Top;
        answer.Margin = new(0, 0, 12, 6);
        Grid.SetRow(answerScroll, 1);
        return new Grid
        {
            RowDefinitions = new("Auto,*"), RowSpacing = 7, Margin = new(2, 12, 2, 10),
            Children = { toolbar, answerScroll }
        };
    }

    Control Microphone()
    {
        var mic = LineIcon("M5,5 A3,3 0 0 1 11,5 L11,11 A3,3 0 0 1 5,11 Z M2,10 L2,11 A6,6 0 0 0 14,11 L14,10 M8,17 L8,20 M5,20 L11,20", Caption, 1.6);
        voiceLabel.Margin = new(2, 0, 8, 0);
        micState.TextAlignment = TextAlignment.Right;
        var options = Row("Auto,Auto,Auto,Auto,Auto,*", 6, mic, voiceLabel, micOff, micKey, micAuto, micState);
        return new Border
        {
            Background = Brush.Parse("#182431"), CornerRadius = new(9), Padding = new(11, 7),
            Child = new StackPanel { Spacing = 5, Children = { options, voiceHint } }
        };
    }

    Control Signal()
    {
        var track = new Border
        {
            Width = MeterWidth, Height = 6, Background = Brush.Parse("#273749"),
            CornerRadius = new(3), Child = meter
        };
        source.TextAlignment = TextAlignment.Right;
        var signal = Row("Auto,Auto,Auto,*,Auto", 10, dot, status, timer, source, track);
        signal.Margin = new(2, 10);
        return signal;
    }

    Control Setup()
    {
        consent.Content = terms;
        consent.HorizontalAlignment = HorizontalAlignment.Stretch;
        setup.Children.Add(Row("Auto,*,Auto", 10, keyLabel, new Grid { Children = { apiKey, keyHint } }, keyToggle));
        setup.Children.Add(consent);
        setup.Margin = new(0, 1, 0, 8);
        return setup;
    }

    Control LayoutContent()
    {
        Resources["ButtonBackgroundDisabled"] = Brush.Parse("#1B2531");
        Resources["ButtonForegroundDisabled"] = Brush.Parse("#879AAF");
        Resources["ButtonBackgroundPointerOver"] = Brush.Parse("#314559");
        Resources["ButtonForegroundPointerOver"] = TextColor;
        Resources["ButtonBackgroundPressed"] = Brush.Parse("#182431");
        Resources["ButtonForegroundPressed"] = Mint;
        language.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        start.Resources["ButtonBackgroundDisabled"] = Brush.Parse("#253F40");
        start.Resources["ButtonForegroundDisabled"] = Brush.Parse("#8FBAB0");
        pause.Resources["ButtonBackgroundDisabled"] = Brush.Parse("#302C28");
        pause.Resources["ButtonForegroundDisabled"] = Brush.Parse("#B29F80");
        var actions = Row("1.2*,1.1*,0.72*,1.3*", 8, start, pause, test, model);
        actions.MinHeight = 46;
        foreach (Button button in actions.Children)
            button.Padding = new(4, 6);
        result.Margin = new(0, 9, 0, 0);
        info.Margin = new(0, 4, 0, 0);
        var controls = new StackPanel { Children = { Microphone(), Signal(), Setup(), actions, result, info } };
        var content = new Grid
        {
            RowDefinitions = new("Auto,Auto,*,Auto"), Margin = new(22, 0, 22, 14),
            Children = { Header(), QuestionBox(), AnswerBox(), controls }
        };
        for (int i = 0; i < content.Children.Count; i++)
            Grid.SetRow(content.Children[i], i);
        return content;
    }
}
