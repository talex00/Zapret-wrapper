using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using ZapretWrapper.Models;
using ZapretWrapper.Services;

namespace ZapretWrapper;

/// <summary>
/// Поведение системного трея. Крестик скрывает окно, но не останавливает обход;
/// завершить процесс можно только через пункт «Выйти» в контекстном меню.
/// </summary>
public partial class MainWindow
{
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private System.Drawing.Icon? _trayIconImage;
    private System.Windows.Forms.ToolStripMenuItem? _trayStatusItem;
    private System.Windows.Forms.ToolStripMenuItem? _trayToggleItem;
    private bool _allowClose;
    private bool _minimizeHintShown;

    private void InitializeTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();

        _trayStatusItem = new System.Windows.Forms.ToolStripMenuItem("Обход остановлен")
        {
            Enabled = false
        };

        var openItem = new System.Windows.Forms.ToolStripMenuItem("Открыть Zapret Wrapper");
        openItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));

        _trayToggleItem = new System.Windows.Forms.ToolStripMenuItem("Включить обход");
        _trayToggleItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(ToggleBypassFromTray));

        var exitItem = new System.Windows.Forms.ToolStripMenuItem("Выйти");
        exitItem.Click += (_, _) => Dispatcher.BeginInvoke(new Action(ExitFromTray));

        menu.Items.Add(_trayStatusItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(openItem);
        menu.Items.Add(_trayToggleItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);
        menu.Opening += (_, _) => UpdateTrayState();

        var executable = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(executable))
        {
            using var extracted = System.Drawing.Icon.ExtractAssociatedIcon(executable);
            if (extracted is not null)
                _trayIconImage = (System.Drawing.Icon)extracted.Clone();
        }

        _trayIconImage ??= (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();

        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = _trayIconImage,
            Text = "Zapret Wrapper",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(RestoreFromTray));

        Closing += HideToTrayOnClose;
        System.Windows.Application.Current.SessionEnding += (_, _) => _allowClose = true;

        if (App.Runner is ZapretRunner runner)
            runner.StateChanged += (_, _) => UpdateTrayState();

        UpdateTrayState();
    }

    private void HideToTrayOnClose(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;

        e.Cancel = true;
        Hide();
        ShowInTaskbar = false;

        if (_minimizeHintShown || _trayIcon is null) return;

        _minimizeHintShown = true;
        _trayIcon.ShowBalloonTip(
            2500,
            "Zapret Wrapper продолжает работать",
            "Окно скрыто в трей. Управление обходом и выход — по правой кнопке мыши.",
            System.Windows.Forms.ToolTipIcon.Info);
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ToggleBypassFromTray()
    {
        var runner = App.Runner;
        if (runner is null) return;

        if (runner.IsRunning)
        {
            if (!runner.Stop())
                ShowTrayError("Не удалось остановить обход", runner.LastError);

            UpdateTrayState();
            return;
        }

        if (!runner.IsValid)
        {
            ShowTrayError("Обход не запущен", "Сначала откройте приложение и укажите папку zapret.");
            return;
        }

        StrategyCatalog.Reload();
        var strategy = StrategyCatalog.FindById(SettingsService.Current.SelectedStrategyId)
                       ?? StrategyCatalog.All.FirstOrDefault();

        if (strategy is null)
        {
            ShowTrayError("Обход не запущен", "В папке zapret не найдены стратегии.");
            return;
        }

        // Если сохранённая стратегия исчезла, запоминаем безопасный первый вариант,
        // чтобы главное окно и трей показывали один и тот же выбор.
        if (SettingsService.Current.SelectedStrategyId != strategy.Id)
        {
            SettingsService.Current.SelectedStrategyId = strategy.Id;
            SettingsService.Save();
        }

        if (!runner.Start(strategy))
            ShowTrayError("Не удалось запустить обход", runner.LastError);

        UpdateTrayState();
    }

    private void UpdateTrayState()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(UpdateTrayState));
            return;
        }

        if (_trayIcon is null || _trayStatusItem is null || _trayToggleItem is null)
            return;

        var runner = App.Runner;
        var running = runner?.IsRunning == true;
        var strategyName = runner?.CurrentStrategy?.Name;

        _trayStatusItem.Text = running
            ? string.IsNullOrWhiteSpace(strategyName)
                ? "Обход работает"
                : "Работает: " + strategyName
            : "Обход остановлен";

        _trayToggleItem.Text = running ? "Выключить обход" : "Включить обход";
        _trayIcon.Text = running ? "Zapret Wrapper — обход работает" : "Zapret Wrapper — остановлен";
    }

    private void ShowTrayError(string title, string? details)
    {
        _trayIcon?.ShowBalloonTip(
            3500,
            title,
            string.IsNullOrWhiteSpace(details) ? "Причина неизвестна." : details,
            System.Windows.Forms.ToolTipIcon.Warning);
    }

    private void ExitFromTray()
    {
        _allowClose = true;
        DisposeTray();
        System.Windows.Application.Current.Shutdown();
    }

    private void DisposeTray()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.ContextMenuStrip?.Dispose();
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _trayIconImage?.Dispose();
        _trayIconImage = null;
    }
}
