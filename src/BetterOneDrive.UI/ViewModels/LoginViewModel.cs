using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterOneDrive.UI.ViewModels;

/// <summary>
/// The complete sign-in surface: browser-account discovery, account choice, Microsoft's
/// official browser flow, cancellation, retry and user-facing failure messages.
/// The main window only reacts to <see cref="SignedIn"/>; it owns no login state.
/// </summary>
public sealed class LoginViewModel : ObservableObject
{
    private enum LoginAction
    {
        None,
        BrowserAccount,
        MicrosoftAccount
    }

    private readonly WebAuthService _auth;
    private CancellationTokenSource? _operation;
    private LoginAction _lastAction;
    private bool _initialized;
    private bool _isDetecting;
    private bool _isBusy;
    private bool _isUnavailable;
    private string? _errorMessage;
    private string _busyTitle = "正在连接 Microsoft";
    private string _busyDetail = "请稍候，应用正在准备登录。";
    private LoginAccountItemViewModel? _selectedAccount;

    public LoginViewModel(WebAuthService auth)
    {
        _auth = auth;
        Accounts = [];
        ContinueCommand = new AsyncRelayCommand(ContinueAsync, CanContinue);
        MicrosoftAccountCommand = new AsyncRelayCommand(
            SignInWithMicrosoftAsync,
            () => CanUseMicrosoftAccount && !IsBusy);
        RefreshCommand = new AsyncRelayCommand(
            RefreshAsync,
            () => !IsBusy && !IsDetecting);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => HasError && !IsBusy);
    }

    public event EventHandler? SignedIn;

    public ObservableCollection<LoginAccountItemViewModel> Accounts { get; }

    public AsyncRelayCommand ContinueCommand { get; }

    public AsyncRelayCommand MicrosoftAccountCommand { get; }

    public AsyncRelayCommand RefreshCommand { get; }

    public RelayCommand CancelCommand { get; }

    public AsyncRelayCommand RetryCommand { get; }

    public LoginAccountItemViewModel? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            var previous = _selectedAccount;
            if (!SetProperty(ref _selectedAccount, value))
            {
                return;
            }

            if (previous is not null)
            {
                previous.IsSelected = false;
            }

            if (value is not null)
            {
                value.IsSelected = true;
            }

            OnPropertyChanged(nameof(HasSelectedAccount));
            OnPropertyChanged(nameof(ContinueLabel));
            ContinueCommand.NotifyCanExecuteChanged();
        }
    }

    public bool HasAccounts => Accounts.Count > 0;

    public bool HasSelectedAccount => SelectedAccount is not null;

    public string AccountCountLabel => Accounts.Count == 1
        ? "1 个账号"
        : $"{Accounts.Count} 个账号";

    public string ContinueLabel => SelectedAccount is null
        ? "选择一个账号"
        : "使用此账号";

    public bool IsDetecting
    {
        get => _isDetecting;
        private set
        {
            if (SetProperty(ref _isDetecting, value))
            {
                RaiseLayout();
                ContinueCommand.NotifyCanExecuteChanged();
                MicrosoftAccountCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
                RaiseLayout();
                ContinueCommand.NotifyCanExecuteChanged();
                MicrosoftAccountCommand.NotifyCanExecuteChanged();
                RefreshCommand.NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
                RetryCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsNotBusy => !IsBusy;

    public bool IsUnavailable
    {
        get => _isUnavailable;
        private set
        {
            if (SetProperty(ref _isUnavailable, value))
            {
                OnPropertyChanged(nameof(CanUseMicrosoftAccount));
                RaiseLayout();
                MicrosoftAccountCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool CanUseMicrosoftAccount => !IsUnavailable && !IsDetecting && _auth.IsAvailable;

    public bool ShowAccounts => !IsBusy && !IsDetecting && HasAccounts;

    public bool ShowEmptyState => !IsBusy && !IsDetecting && !HasAccounts;

    public bool ShowDetecting => IsDetecting;

    public bool ShowBusy => IsBusy;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(ShowError));
                RetryCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool ShowError => HasError && !IsBusy;

    public string BusyTitle
    {
        get => _busyTitle;
        private set => SetProperty(ref _busyTitle, value);
    }

    public string BusyDetail
    {
        get => _busyDetail;
        private set => SetProperty(ref _busyDetail, value);
    }

    public async Task InitializeAsync(bool forceRefresh = false)
    {
        if (IsBusy)
        {
            return;
        }

        if (_initialized && !forceRefresh)
        {
            return;
        }

        _initialized = true;
        await DetectAccountsAsync(preserveError: false);
    }

    /// <summary>
    /// Called when the saved session expires. Keeps the explanation visible while refreshing
    /// the browser-account list, so the login page does not look like an unrelated reset.
    /// </summary>
    public async Task ShowSessionExpiredAsync(string message)
    {
        ErrorMessage = message;
        SelectedAccount = null;
        Accounts.Clear();
        await DetectAccountsAsync(preserveError: true);
    }

    public void SetUnavailable(string message)
    {
        IsUnavailable = true;
        ErrorMessage = message;
    }

    public async Task ShowStartupErrorAsync(string message)
    {
        ErrorMessage = message;
        await DetectAccountsAsync(preserveError: true);
    }

    private async Task DetectAccountsAsync(bool preserveError)
    {
        if (IsDetecting || IsBusy)
        {
            return;
        }

        if (!preserveError)
        {
            ErrorMessage = null;
        }

        IsDetecting = true;
        SelectedAccount = null;
        try
        {
            var accounts = await _auth.DetectBrowserAccountsAsync();
            Accounts.Clear();
            foreach (var account in accounts)
            {
                Accounts.Add(new LoginAccountItemViewModel(account));
            }

            if (Accounts.Count > 0)
            {
                SelectedAccount = Accounts[0];
            }

            AppLog.Info(
                $"Login: detected {Accounts.Count} browser account(s); the sign-in surface is ready.");
        }
        catch (Exception ex)
        {
            AppLog.Info("Login: browser account detection failed: " + ex.GetType().Name);
            if (!preserveError)
            {
                ErrorMessage = "无法读取浏览器账号。你仍然可以使用 Microsoft 账户登录。";
            }
        }
        finally
        {
            IsDetecting = false;
            RaiseAccounts();
        }
    }

    private async Task RefreshAsync()
    {
        ErrorMessage = null;
        _lastAction = LoginAction.None;
        await DetectAccountsAsync(preserveError: false);
    }

    private async Task ContinueAsync()
    {
        if (SelectedAccount is null || IsBusy)
        {
            return;
        }

        var account = SelectedAccount.Account;
        await RunAsync(
            LoginAction.BrowserAccount,
            "正在验证浏览器账号",
            $"正在使用 {account.Browser} 中的 {account.Title}。如果账号已过期，会自动打开 Microsoft 登录窗口。",
            token => _auth.SignInWithBrowserAccountAsync(account, token));
    }

    private async Task SignInWithMicrosoftAsync()
    {
        if (IsBusy || !CanUseMicrosoftAccount)
        {
            return;
        }

        await RunAsync(
            LoginAction.MicrosoftAccount,
            "正在打开 Microsoft 登录",
            "登录窗口由 Microsoft 提供。请在新窗口中完成登录，此页会自动继续。",
            token => _auth.SignInAsync(token));
    }

    private async Task RunAsync(
        LoginAction action,
        string title,
        string detail,
        Func<CancellationToken, Task> operation)
    {
        _lastAction = action;
        ErrorMessage = null;
        BusyTitle = title;
        BusyDetail = detail;
        IsBusy = true;
        _operation = new CancellationTokenSource();
        try
        {
            await operation(_operation.Token);
            AppLog.Info("Login: Microsoft session established.");
            SignedIn?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "登录已取消。你可以重新选择账号。";
        }
        catch (Exception ex)
        {
            AppLog.Error("Login: sign-in failed.", ex);
            ErrorMessage = Describe(ex);
        }
        finally
        {
            IsBusy = false;
            _operation?.Dispose();
            _operation = null;
            RaiseAccounts();
        }
    }

    private void Cancel()
    {
        if (!IsBusy)
        {
            return;
        }

        BusyDetail = "正在取消登录并关闭登录窗口…";
        _operation?.Cancel();
    }

    private async Task RetryAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (_lastAction == LoginAction.BrowserAccount && SelectedAccount is not null)
        {
            await ContinueAsync();
            return;
        }

        if (_lastAction == LoginAction.MicrosoftAccount)
        {
            await SignInWithMicrosoftAsync();
            return;
        }

        await InitializeAsync(forceRefresh: true);
    }

    private void RaiseAccounts()
    {
        OnPropertyChanged(nameof(HasAccounts));
        OnPropertyChanged(nameof(AccountCountLabel));
        RaiseLayout();
        ContinueCommand.NotifyCanExecuteChanged();
    }

    private void RaiseLayout()
    {
        OnPropertyChanged(nameof(ShowAccounts));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowDetecting));
        OnPropertyChanged(nameof(ShowBusy));
        OnPropertyChanged(nameof(ShowError));
    }

    private bool CanContinue()
    {
        return !IsBusy && !IsDetecting && SelectedAccount is not null;
    }

    private static string Describe(Exception exception)
    {
        if (exception is CookieLoginException)
        {
            var message = exception.Message;
            if (message.Contains("0x80010108", StringComparison.OrdinalIgnoreCase)
                || message.Contains("0x80080005", StringComparison.OrdinalIgnoreCase)
                || message.Contains("断开", StringComparison.Ordinal))
            {
                return "登录组件未能连接。请完全退出旧的 BetterOneDrive 实例后重试。";
            }

            if (message.Contains("0x80070005", StringComparison.OrdinalIgnoreCase)
                || message.Contains("拒绝访问", StringComparison.Ordinal))
            {
                return "Windows 拒绝了登录组件的访问。请以普通权限启动 BetterOneDrive 后重试。";
            }

            if (message.Contains("超时", StringComparison.Ordinal))
            {
                return "登录窗口等待超时。请重新尝试，并在 Microsoft 窗口中完成登录。";
            }

            var cleaned = message.Replace("内嵌登录失败：", string.Empty, StringComparison.Ordinal).Trim();
            return string.IsNullOrWhiteSpace(cleaned)
                ? "登录没有完成，请重试。"
                : cleaned;
        }

        if (exception is AuthenticationRequiredException)
        {
            return exception.Message;
        }

        return UserFacingError.From(exception);
    }
}

public sealed class LoginAccountItemViewModel : ObservableObject
{
    private bool _isSelected;

    public LoginAccountItemViewModel(BrowserAccount account)
    {
        Account = account;
    }

    public BrowserAccount Account { get; }

    public string Title => Account.Title;

    public string Detail => Account.Detail;

    public string Browser => Account.Browser;

    public string Initial => string.IsNullOrWhiteSpace(Account.Browser)
        ? "M"
        : Account.Browser[..1].ToUpperInvariant();

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}