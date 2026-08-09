using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using ZapretWrapper.Services;
using ZapretWrapper.Styles;
using ZapretWrapper.Views;

namespace ZapretWrapper;

public partial class MainWindow : Window
{
    /// <summary>
    /// В простом режиме ширина фиксирована, а высота вычисляется по содержимому.
    /// Так элементы остаются прежнего размера, но пустое место под ними исчезает.
    /// </summary>
    private const double SimpleWidth = 400;
    private const double SimpleMinWidth = 360;
    private const double SimpleMinHeight = 240;

    private bool _initialized;
    private bool _advanced;
    private readonly Dictionary<string, FrameworkElement> _pageCache = new();

    public MainWindow()
    {
        InitializeComponent();
        _initialized = true;

        SourceInitialized += (_, _) => WindowChrome.Apply(this);
        Activated += (_, _) => WindowChrome.Apply(this);
        ThemeManager.ThemeChanged += (_, _) =>
        {
            WindowChrome.Apply(this);

            // ApplyChrome записывает кисти локальными значениями, а не через DynamicResource,
            // так что смена темы сама их не подхватит — пересчитываем вручную.
            ApplyChrome();
        };

        SizeChanged += (_, e) =>
        {
            if (PageHost.Content is HomePage hp)
                hp.HandleResize(e.NewSize.Width);
        };

        if (App.Runner is ZapretRunner runner)
            runner.StateChanged += (_, _) => RefreshStatus();

        NavigateTo("home");
        ApplyChrome();
        ApplySimpleSize();
        InitializeTray();
        RefreshStatus();
        Dispatcher.BeginInvoke(new System.Action(ResizeCurrentPage),
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private void ResizeCurrentPage()
    {
        if (PageHost.Content is HomePage hp)
            hp.HandleResize(ActualWidth);
    }

    /// <summary>
    /// В простом режиме окно содержит один блок, и серое полотно под ним только
    /// мешает: видно не содержимое окна, а карточка, лежащая на фоне. Поэтому там
    /// страница и полоса состояния красятся в цвет самой карточки, а карточка теряет
    /// рамку и отступы (SetChromeless).
    ///
    /// В расширенном режиме всё как было: там блоков много, и фон с границами
    /// разделяют их между собой.
    /// </summary>
    private void ApplyChrome()
    {
        var surface = (System.Windows.Media.Brush)FindResource("SurfaceBrush");

        PageHost.Background = _advanced
            ? (System.Windows.Media.Brush)FindResource("BackgroundBrush")
            : surface;

        HeaderBar.Background = _advanced
            ? (System.Windows.Media.Brush)FindResource("SidebarBrush")
            : surface;

        // Разделитель под шапкой нужен только там, где она отделяет себя от другого фона.
        HeaderBar.BorderThickness = _advanced
            ? new Thickness(0, 0, 0, 1)
            : new Thickness(0);

        if (PageHost.Content is HomePage hp)
            hp.SetChromeless(!_advanced);
    }

    /// <summary>
    /// В простом режиме не задаём запас высоты числом. WPF измеряет только видимые
    /// блоки и делает окно ровно по ним; при появлении/скрытии состояния или раскрытии
    /// «Подробностей» высота пересчитывается автоматически. ScrollViewer и MaxHeight
    /// не дают разросшемуся журналу выйти за рабочую область экрана.
    /// </summary>
    private void ApplySimpleSize()
    {
        if (_advanced) return;
        if (WindowState != WindowState.Normal) return;

        MinWidth = SimpleMinWidth;
        MinHeight = SimpleMinHeight;
        MaxWidth = double.PositiveInfinity;
        MaxHeight = System.Math.Max(SimpleMinHeight, SystemParameters.WorkArea.Height - 40);
        Width = SimpleWidth;
        SizeToContent = System.Windows.SizeToContent.Height;

        // Итоговая высота известна только после прохода layout, поэтому центрируем
        // отложенно. Иначе расчёт использовал бы старую высоту большого окна.
        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            if (_advanced || WindowState != WindowState.Normal) return;

            UpdateLayout();
            var area = SystemParameters.WorkArea;
            Left = area.Left + (area.Width - ActualWidth) / 2;
            Top = area.Top + (area.Height - ActualHeight) / 2;
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void PrepareLargeWindow()
    {
        SizeToContent = System.Windows.SizeToContent.Manual;
        MaxWidth = double.PositiveInfinity;
        MaxHeight = double.PositiveInfinity;
        MinWidth = 720;
        MinHeight = 520;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (sender is not RadioButton rb) return;

        var tag = rb.Name switch
        {
            nameof(NavHome) => "home",
            nameof(NavStrategies) => "strategies",
            nameof(NavTesting) => "testing",
            nameof(NavLogs) => "logs",
            nameof(NavSettings) => "settings",
            _ => "home"
        };

        NavigateTo(tag);
    }

    private void NavigateTo(string page)
    {
        if (!_pageCache.TryGetValue(page, out var target))
        {
            target = page switch
            {
                "home" => new HomePage(),
                "strategies" => new StrategiesPage(),
                "testing" => new TestingPage(),
                "logs" => new LogsPage(),
                "settings" => new SettingsPage(),
                _ => new HomePage()
            };
            _pageCache[page] = target;
        }

        // Страницы кешируются, поэтому изменённые настройки (путь к zapret, цели)
        // нужно подхватывать при каждом возврате на страницу.
        switch (target)
        {
            case HomePage hp:
                hp.RefreshFromSettings();

                // Страница кешируется и переживает переключения режима, так что вид
                // карточек нужно задавать каждый раз, а не один раз при создании.
                hp.SetChromeless(!_advanced);
                break;
            case TestingPage tp:
                tp.RefreshFromSettings();
                break;
            case StrategiesPage sp:
                sp.Refresh();
                break;
        }

        PageHost.Content = target;

        // В простом режиме бокового меню нет, поэтому единственный путь назад —
        // кнопка в шапке. На главной она была бы бессмысленной.
        BackButton.Visibility = page == "home" ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Переключатель «простой / расширенный»: аналог раскрытия окна по мере надобности.</summary>
    private void AdvancedToggle_Click(object sender, RoutedEventArgs e) => SetAdvanced(!_advanced);

    private void SetAdvanced(bool on)
    {
        _advanced = on;

        Sidebar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = on ? new GridLength(220) : new GridLength(0);
        AdvancedButton.Content = on ? "Простой режим" : "Расширенный режим";

        if (on)
        {
            // SizeToContent должен быть выключен до изменения размеров, иначе WPF
            // тут же стянет расширенное окно обратно к размеру главной.
            PrepareLargeWindow();
            if (Width < 1180) Width = 1240;
            if (Height < 760) Height = 820;
            ApplyChrome();
            return;
        }

        NavHome.IsChecked = true;
        NavigateTo("home");
        ApplyChrome();
        ApplySimpleSize();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        NavHome.IsChecked = true;
        NavigateTo("home");
        ApplyChrome();

        // Возврат с автоподбора: окно было раздвинуто под таблицу результатов.
        ApplySimpleSize();
    }

    /// <summary>
    /// Автоподбор с главной страницы: переходим на «Тестирование» и сразу стартуем прогон,
    /// чтобы вторичный сценарий не требовал изучения меню.
    /// </summary>
    public void GoToAutoPick()
    {
        PrepareLargeWindow();
        if (Width < 1080) Width = 1140;
        if (Height < 720) Height = 800;

        NavTesting.IsChecked = true;
        NavigateTo("testing");

        if (PageHost.Content is TestingPage tp)
            Dispatcher.BeginInvoke(new System.Action(tp.StartAutoPick),
                System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// Может вызываться из событий раннера, поэтому сначала гарантируем UI-поток:
    /// обращение к элементам окна из пула потоков валило приложение.
    /// </summary>
    public void RefreshStatus()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new System.Action(RefreshStatus));
            return;
        }

        var runner = App.Runner;
        if (runner is null) return;

        if (runner.IsRunning)
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            StatusText.Text = "Работает";
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");

            var running = runner.CurrentStrategy
                ?? Models.StrategyCatalog.FindById(SettingsService.Current.SelectedStrategyId);
            ProfileText.Text = running is null ? "" : "· " + running.Name;
            ProfileText.Visibility = running is null ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("DangerBrush");
            StatusText.Text = "Остановлено";
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");

            // Имя профиля в остановленном состоянии — лишний шум.
            ProfileText.Text = "";
            ProfileText.Visibility = Visibility.Collapsed;
        }

        if (PageHost.Content is HomePage hp) hp.RefreshFlow();
    }
}
