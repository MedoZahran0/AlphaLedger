using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AlphaLedger.App.Localization;
using AlphaLedger.App.Services;
using Microsoft.Web.WebView2.Core;

namespace AlphaLedger.App.Views;

public partial class PortalBrowserView : UserControl
{
    public static readonly DependencyProperty PortalUrlProperty = DependencyProperty.Register(
        nameof(PortalUrl), typeof(string), typeof(PortalBrowserView), new PropertyMetadata(string.Empty, OnPortalUrlChanged));

    public static readonly DependencyProperty PortalNameProperty = DependencyProperty.Register(
        nameof(PortalName), typeof(string), typeof(PortalBrowserView), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PortalUsernameProperty = DependencyProperty.Register(
        nameof(PortalUsername), typeof(string), typeof(PortalBrowserView), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty PortalPasswordProperty = DependencyProperty.Register(
        nameof(PortalPassword), typeof(string), typeof(PortalBrowserView), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty CompanyNameProperty = DependencyProperty.Register(
        nameof(CompanyName), typeof(string), typeof(PortalBrowserView), new PropertyMetadata(string.Empty));

    private bool _isInitialized;
    private bool _runtimeUnavailable;
    private bool _initializationStarted;
    private bool _eventsAttached;
    private bool _extensionChangeSubscribed;
    private readonly SemaphoreSlim _extensionSyncGate = new(1, 1);
    private readonly HashSet<string> _autoLoginAttemptedUrls = new(StringComparer.OrdinalIgnoreCase);
    private Uri? _homeUri;

    private static Task<CoreWebView2Environment>? _environmentTask;
    private static readonly object _environmentLock = new();

    public PortalBrowserView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public string PortalUrl
    {
        get => (string)GetValue(PortalUrlProperty);
        set => SetValue(PortalUrlProperty, value);
    }

    public string PortalName
    {
        get => (string)GetValue(PortalNameProperty);
        set => SetValue(PortalNameProperty, value);
    }

    public string PortalUsername
    {
        get => (string)GetValue(PortalUsernameProperty);
        set => SetValue(PortalUsernameProperty, value);
    }

    public string PortalPassword
    {
        get => (string)GetValue(PortalPasswordProperty);
        set => SetValue(PortalPasswordProperty, value);
    }

    public string CompanyName
    {
        get => (string)GetValue(CompanyNameProperty);
        set => SetValue(CompanyNameProperty, value);
    }

    private static void OnPortalUrlChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs eventArgs)
    {
        var view = (PortalBrowserView)dependencyObject;
        if (view._isInitialized)
            view.NavigateToConfiguredPortal();
    }

    private async void OnLoaded(object sender, RoutedEventArgs eventArgs)
    {
        if (!_extensionChangeSubscribed)
        {
            BrowserExtensionStore.ConfigurationChanged += OnExtensionConfigurationChanged;
            _extensionChangeSubscribed = true;
        }

        if (_runtimeUnavailable)
            return;

        if (_isInitialized)
            return;

        // Prevent re-entrant initialization (e.g. Loaded firing again while the
        // first initialization is still awaiting). The first call will finish
        // and set _isInitialized.
        if (_initializationStarted)
            return;

        _initializationStarted = true;

        try
        {
            var availableVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (string.IsNullOrWhiteSpace(availableVersion))
            {
                _runtimeUnavailable = true;
                RuntimeUnavailablePanel.Visibility = Visibility.Visible;
                Browser.Visibility = Visibility.Collapsed;
                RuntimeUnavailableText.Text = LocalizationService.Instance.GetString("PortalRuntimeUnavailable");
                StatusText.Text = LocalizationService.Instance.GetString("PortalRuntimeUnavailable");
                _initializationStarted = false;
                return;
            }

            if (Browser.CoreWebView2 is null)
            {
                var environment = await GetSharedEnvironmentAsync();
                // Re-check after await: another path may have initialized it.
                if (Browser.CoreWebView2 is null)
                    await Browser.EnsureCoreWebView2Async(environment);
            }

            await TrySyncBrowserExtensionsAsync();

            AttachCoreWebView2Events();

            _isInitialized = true;
            NavigateToConfiguredPortal();
        }
        catch (Exception ex)
        {
            // WebView2 may already be initialized (possibly with a different
            // environment instance). In that case CoreWebView2 is usable.
            if (Browser.CoreWebView2 is not null)
            {
                await TrySyncBrowserExtensionsAsync();
                AttachCoreWebView2Events();
                _isInitialized = true;
                NavigateToConfiguredPortal();
                return;
            }

            _initializationStarted = false;
            _runtimeUnavailable = true;
            RuntimeUnavailablePanel.Visibility = Visibility.Visible;
            Browser.Visibility = Visibility.Collapsed;
            var message = $"WebView2 initialization failed: {ex.GetType().Name}: {ex.Message}";
            StatusText.Text = message;
            RuntimeUnavailableText.Text = LocalizationService.Instance.GetString("PortalRuntimeUnavailable") + " " + ex.Message;
            try
            {
                var logPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AlphaLedger",
                    "webview2-error.log");
                Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
                File.AppendAllText(logPath, $"[{DateTime.Now:O}] {ex}\n");
            }
            catch
            {
            }
            System.Diagnostics.Debug.WriteLine(message);
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void AttachCoreWebView2Events()
    {
        if (_eventsAttached || Browser.CoreWebView2 is null)
            return;

        Browser.CoreWebView2.NavigationStarting -= OnNavigationStarting;
        Browser.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
        Browser.CoreWebView2.ProcessFailed -= OnProcessFailed;
        Browser.CoreWebView2.NavigationStarting += OnNavigationStarting;
        Browser.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
        Browser.CoreWebView2.ProcessFailed += OnProcessFailed;
        _eventsAttached = true;
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        try
        {
            var logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AlphaLedger",
                "webview2-error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] WebView2 process failed: {e.ProcessFailedKind} {e.Reason}\n");
        }
        catch
        {
        }
        StatusText.Text = LocalizationService.Instance.GetString("PortalNavigationFailed");
    }

    private static async Task<CoreWebView2Environment> GetSharedEnvironmentAsync()
    {
        Task<CoreWebView2Environment>? task;
        lock (_environmentLock)
        {
            if (_environmentTask is null)
            {
                var userDataFolder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AlphaLedger",
                    "WebView2");
                Directory.CreateDirectory(userDataFolder);
                var options = new CoreWebView2EnvironmentOptions
                {
                    AreBrowserExtensionsEnabled = true
                };
                _environmentTask = CoreWebView2Environment.CreateAsync(
                    browserExecutableFolder: null,
                    userDataFolder: userDataFolder,
                    options: options);
            }
            task = _environmentTask;
        }

        try
        {
            return await task;
        }
        catch
        {
            lock (_environmentLock)
            {
                _environmentTask = null;
            }
            throw;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs eventArgs)
    {
        if (_extensionChangeSubscribed)
        {
            BrowserExtensionStore.ConfigurationChanged -= OnExtensionConfigurationChanged;
            _extensionChangeSubscribed = false;
        }
    }

    private async void OnExtensionConfigurationChanged(object? sender, EventArgs eventArgs)
    {
        if (!_isInitialized || Browser.CoreWebView2 is null)
            return;

        await TrySyncBrowserExtensionsAsync();
    }

    private async Task TrySyncBrowserExtensionsAsync()
    {
        try
        {
            await SyncBrowserExtensionsAsync();
        }
        catch (Exception ex)
        {
            LogExtensionError("Could not apply browser extension changes", ex);
            StatusText.Text = $"Extension update failed: {ex.Message}";
        }
    }

    private void NavigateToConfiguredPortal()
    {
        if (string.IsNullOrWhiteSpace(PortalUrl))
        {
            StatusText.Text = LocalizationService.Instance.GetString("PortalSelectAccount");
            _homeUri = null;
            return;
        }

        if (!TryGetHttpsUri(PortalUrl, out var uri))
        {
            StatusText.Text = LocalizationService.Instance.GetString("PortalInvalidHttpsUrl");
            _homeUri = null;
            return;
        }

        _homeUri = uri;
        _autoLoginAttemptedUrls.Clear();
        Browser.CoreWebView2?.Navigate(uri.AbsoluteUri);
    }

    private void Back_Click(object sender, RoutedEventArgs eventArgs)
    {
        if (Browser.CoreWebView2?.CanGoBack == true)
            Browser.CoreWebView2.GoBack();
    }

    private void Forward_Click(object sender, RoutedEventArgs eventArgs)
    {
        if (Browser.CoreWebView2?.CanGoForward == true)
            Browser.CoreWebView2.GoForward();
    }

    private void Refresh_Click(object sender, RoutedEventArgs eventArgs) => Browser.CoreWebView2?.Reload();

    private async Task SyncBrowserExtensionsAsync()
    {
        await _extensionSyncGate.WaitAsync();
        try
        {
            var profile = Browser.CoreWebView2?.Profile;
            if (profile is null)
                return;

            var installed = (await profile.GetBrowserExtensionsAsync()).ToList();

            // Finish removals requested in Settings, including removals made while
            // the browser was closed.
            foreach (var removed in BrowserExtensionStore.LoadRemoved())
            {
                var matches = installed.Where(extension =>
                    !string.IsNullOrWhiteSpace(removed.ExtensionId)
                    && string.Equals(extension.Id, removed.ExtensionId, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                // Legacy entries have no saved ID. Only remove by name when
                // exactly one installed extension can match the old entry.
                if (string.IsNullOrWhiteSpace(removed.ExtensionId))
                {
                    var sameName = installed.Where(extension =>
                        string.Equals(extension.Name, removed.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (sameName.Count == 1)
                        matches = sameName;
                }

                foreach (var extension in matches)
                {
                    await extension.RemoveAsync();
                    installed.Remove(extension);
                }

                BrowserExtensionStore.CompleteRemoval(removed);
            }

            var configured = BrowserExtensionStore.Load()
                .Where(entry => Directory.Exists(entry.FolderPath)
                    && File.Exists(Path.Combine(entry.FolderPath, "manifest.json")))
                .ToList();
            var changed = false;

            // Migrate older entries that predate ExtensionId. Name matching is
            // accepted only when it is unambiguous on both sides.
            foreach (var entry in configured.Where(item => string.IsNullOrWhiteSpace(item.ExtensionId)))
            {
                var sameNameEntries = configured.Count(item =>
                    string.Equals(item.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
                var sameNameInstalled = installed.Where(extension =>
                    string.Equals(extension.Name, entry.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (sameNameEntries == 1 && sameNameInstalled.Count == 1)
                {
                    entry.ExtensionId = sameNameInstalled[0].Id;
                    changed = true;
                }
            }

            foreach (var entry in configured)
            {
                var extension = !string.IsNullOrWhiteSpace(entry.ExtensionId)
                    ? installed.FirstOrDefault(item =>
                        string.Equals(item.Id, entry.ExtensionId, StringComparison.OrdinalIgnoreCase))
                    : null;

                if (extension is not null)
                {
                    await extension.EnableAsync(entry.IsEnabled);
                    continue;
                }

                if (!entry.IsEnabled)
                    continue;

                try
                {
                    var added = await profile.AddBrowserExtensionAsync(entry.FolderPath);
                    entry.ExtensionId = added.Id;
                    installed.Add(added);
                    changed = true;
                }
                catch (Exception ex)
                {
                    LogExtensionError($"Could not install browser extension '{entry.Name}'", ex);
                    StatusText.Text = $"Could not install '{entry.Name}': {ex.Message}";
                }
            }

            if (changed)
                BrowserExtensionStore.Save(configured);
        }
        finally
        {
            _extensionSyncGate.Release();
        }
    }

    private static void LogExtensionError(string message, Exception exception)
    {
        try
        {
            var logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AlphaLedger",
                "webview2-error.log");
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            File.AppendAllText(logPath, $"[{DateTime.Now:O}] {message}: {exception}\n");
        }
        catch
        {
        }

        Debug.WriteLine($"{message}: {exception}");
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs eventArgs)
    {
        if (!Uri.TryCreate(eventArgs.Uri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            eventArgs.Cancel = true;
            StatusText.Text = LocalizationService.Instance.GetString("PortalBlockedScheme");
            return;
        }

        StatusText.Text = LocalizationService.Instance.GetString("PortalConnecting");
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs eventArgs)
    {
        if (!eventArgs.IsSuccess)
        {
            StatusText.Text = LocalizationService.Instance.GetString("PortalNavigationFailed");
            return;
        }

        if (string.IsNullOrWhiteSpace(PortalUsername) || string.IsNullOrWhiteSpace(PortalPassword))
        {
            StatusText.Text = LocalizationService.Instance.GetString("PortalReady");
            return;
        }

        if (!Uri.TryCreate(Browser.CoreWebView2?.Source, UriKind.Absolute, out var currentUri)
            || currentUri.Scheme != Uri.UriSchemeHttps
            || _homeUri is null
            || !(string.Equals(currentUri.Host, _homeUri.Host, StringComparison.OrdinalIgnoreCase)
                || currentUri.Host.EndsWith("." + _homeUri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            // Never inject saved credentials into unrelated third-party pages.
            StatusText.Text = LocalizationService.Instance.GetString("PortalReady");
            return;
        }

        if (!_autoLoginAttemptedUrls.Add(currentUri.AbsoluteUri))
            return;

        try
        {
            var user = System.Text.Json.JsonSerializer.Serialize(PortalUsername);
            var pass = System.Text.Json.JsonSerializer.Serialize(PortalPassword);
            var script = $$"""
                (async function () {
                    const username = {{user}};
                    const password = {{pass}};
                    const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
                    const visible = el => !!(el && (el.offsetWidth || el.offsetHeight || el.getClientRects().length));
                    const setNativeValue = (el, value) => {
                        const proto = el instanceof HTMLTextAreaElement
                            ? HTMLTextAreaElement.prototype
                            : HTMLInputElement.prototype;
                        const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
                        if (setter) setter.call(el, value);
                        else el.value = value;
                        el.dispatchEvent(new Event('input', { bubbles: true }));
                        el.dispatchEvent(new Event('change', { bubbles: true }));
                    };

                    // Usually fills immediately; retry briefly if the portal renders its form asynchronously.
                    for (let attempt = 0; attempt < 20; attempt++) {
                        const inputs = Array.from(document.querySelectorAll('input')).filter(visible);
                        const passwordInput = inputs.find(el => (el.type || '').toLowerCase() === 'password');
                        const usernameInput = inputs.find(el => {
                            if (!el || el === passwordInput ||
                                ['hidden', 'submit', 'button', 'checkbox', 'radio', 'search'].includes((el.type || '').toLowerCase()))
                                return false;
                            const hint = [el.name, el.id, el.autocomplete, el.getAttribute('aria-label'), el.placeholder]
                                .join(' ').toLowerCase();
                            return el.autocomplete === 'username' ||
                                /user|login|email|e-mail|account|tax.?id|username/.test(hint) ||
                                ['text', 'email', 'tel'].includes((el.type || '').toLowerCase());
                        });

                        if (usernameInput && passwordInput && !usernameInput.disabled && !passwordInput.disabled) {
                            setNativeValue(usernameInput, username);
                            setNativeValue(passwordInput, password);

                            const form = passwordInput.form || usernameInput.form;
                            const scope = form || document;
                            const submit = scope.querySelector('button[type="submit"], input[type="submit"]') ||
                                Array.from(scope.querySelectorAll('button')).find(button =>
                                    /login|sign in|دخول|تسجيل/.test((button.innerText || button.value || '').toLowerCase()));

                            if (submit && !submit.disabled) {
                                submit.click();
                                return 'SUBMITTED';
                            }
                            if (form && typeof form.requestSubmit === 'function') {
                                form.requestSubmit();
                                return 'SUBMITTED';
                            }
                            return 'FIELDS_FILLED_NO_SUBMIT';
                        }
                        await sleep(50);
                    }
                    return 'LOGIN_FORM_NOT_FOUND';
                })();
                """;

            var result = await Browser.CoreWebView2!.ExecuteScriptAsync(script);
            if (result.Contains("SUBMITTED", StringComparison.Ordinal))
            {
                StatusText.Text = LocalizationService.Instance.GetString("PortalConnecting");
                return;
            }

            if (result.Contains("FIELDS_FILLED_NO_SUBMIT", StringComparison.Ordinal))
            {
                StatusText.Text = LocalizationService.Instance.GetString("PortalLoginNeedsReview");
                return;
            }

            StatusText.Text = LocalizationService.Instance.GetString("PortalReady");
        }
        catch (Exception ex)
        {
            LogExtensionError("Automatic portal sign-in failed", ex);
            StatusText.Text = LocalizationService.Instance.GetString("PortalLoginNeedsReview");
        }
    }

    private static bool TryGetHttpsUri(string address, out Uri uri)
    {
        return Uri.TryCreate(address, UriKind.Absolute, out uri!) && uri.Scheme == Uri.UriSchemeHttps;
    }
}