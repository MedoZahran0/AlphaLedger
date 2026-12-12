using System.Collections.ObjectModel;
using AlphaLedger.App.Localization;
using AlphaLedger.App.Services;
using AlphaLedger.Core.Abstractions;
using AlphaLedger.Core.Entities;
using AlphaLedger.Core.Enums;
using AlphaLedger.Core.Exceptions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows;

namespace AlphaLedger.App.ViewModels;

public partial class CompanyProfileViewModel : ObservableObject
{
    private readonly ICompanyService _companyService;
    private readonly ICompanyFolderService _folderService;
    private readonly ICompanyArchiveService _archiveService;
    private readonly IOperationService _operationService;
    private readonly ITaxReturnService _taxReturnService;
    private readonly IFeeService _feeService;
    private readonly ICollectionService _collectionService;
    private readonly ICompanyPortalAccountService _portalAccountService;
    private readonly IWindowsDataProtector _dataProtector;
    private readonly WindowsDialogService _dialogs;
    private readonly Guid _companyId;

    public CompanyProfileViewModel(
        ICompanyService companyService,
        ICompanyFolderService folderService,
        ICompanyArchiveService archiveService,
        IOperationService operationService,
        ITaxReturnService taxReturnService,
        IFeeService feeService,
        ICollectionService collectionService,
        ICompanyPortalAccountService portalAccountService,
        IWindowsDataProtector dataProtector,
        WindowsDialogService dialogs,
        Guid companyId)
    {
        _companyService = companyService;
        _folderService = folderService;
        _archiveService = archiveService;
        _operationService = operationService;
        _taxReturnService = taxReturnService;
        _feeService = feeService;
        _collectionService = collectionService;
        _portalAccountService = portalAccountService;
        _dataProtector = dataProtector;
        _dialogs = dialogs;
        _companyId = companyId;
        LocalizationService.Instance.CultureChanged += OnCultureChanged;
    }

    [ObservableProperty] private Company? _company;
    [ObservableProperty] private CompanyFiscalYear? _selectedFiscalYear;
    [ObservableProperty] private bool _isLoading = true;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private bool _folderExists;
    [ObservableProperty] private string? _folderWarning;
    [ObservableProperty] private decimal _totalAgreedFees;
    [ObservableProperty] private decimal _totalCollections;
    [ObservableProperty] private decimal _outstandingBalance;
    [ObservableProperty] private string _totalAgreedFeesDisplay = string.Empty;
    [ObservableProperty] private string _totalCollectionsDisplay = string.Empty;
    [ObservableProperty] private string _outstandingBalanceDisplay = string.Empty;
    [ObservableProperty] private CompanyPortalAccount? _selectedPortalAccount;
    [ObservableProperty] private string _portalName = string.Empty;
    [ObservableProperty] private string _portalUrl = string.Empty;
    [ObservableProperty] private string _portalUsername = string.Empty;
    [ObservableProperty] private string _portalPassword = string.Empty;
    [ObservableProperty] private string? _portalStatus;
    [ObservableProperty] private bool _isPortalVisible;
    [ObservableProperty] private string _portalSavedUsername = string.Empty;
    [ObservableProperty] private string _portalSavedPassword = string.Empty;

    public ObservableCollection<CompanyFiscalYear> FiscalYears { get; } = [];
    public ObservableCollection<OfficeOperation> Operations { get; } = [];
    public ObservableCollection<TaxReturn> TaxReturns { get; } = [];
    public ObservableCollection<Fee> Fees { get; } = [];
    public ObservableCollection<Collection> Collections { get; } = [];
    public ObservableCollection<CompanyAccountEntry> AccountStatement { get; } = [];
    public ObservableCollection<CompanyPortalAccount> PortalAccounts { get; } = [];
    public event Action<Guid, Guid?>? OpenFinancialsRequested;
    public event Action<Guid, Guid?>? OpenOperationsRequested;
    public event Action<Guid, Guid?>? OpenTaxReturnsRequested;
    public event Action<Guid>? OpenArchiveRequested;
    public event Action<Guid, Guid?, Guid?, string?>? AddFeeRequested;
    public event Action<Guid>? OpenFiscalYearsRequested;
    public event Action? EditCompanyRequested;

    [RelayCommand]
    public void EditCompany() => EditCompanyRequested?.Invoke();

    [RelayCommand]
    public void AddFee()
    {
        if (Company is not null)
            AddFeeRequested?.Invoke(Company.Id, SelectedFiscalYear?.Id, null, null);
    }

    [RelayCommand]
    public void AddFeeFromOperation(OfficeOperation? operation)
    {
        if (Company is null || operation is null || operation.CompanyId != Company.Id)
            return;

        AddFeeRequested?.Invoke(
            Company.Id,
            operation.FiscalYearId ?? SelectedFiscalYear?.Id,
            operation.Id,
            operation.Description);
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Company = await _companyService.GetCompanyAsync(_companyId);
            await LoadCompanyActivityAsync();
            await LoadPortalAccountsAsync();
            if (Company != null)
            {
                Company.DocumentStoragePath = await _archiveService.GetCompanyArchiveRootAsync(Company.Id, Company.Code);
                var check = _folderService.CheckFolder(Company.DocumentStoragePath);
                FolderExists = check.Exists;
                FolderWarning = check.Warning;

                FiscalYears.Clear();
                foreach (var year in Company.FiscalYears.OrderByDescending(y => y.StartDate))
                {
                    FiscalYears.Add(year);
                }
                var today = DateOnly.FromDateTime(DateTime.Today);
                SelectedFiscalYear = FiscalYears.FirstOrDefault(year => year.Status == FiscalYearStatus.Active && year.StartDate <= today && year.EndDate >= today)
                    ?? FiscalYears.FirstOrDefault(year => year.Status == FiscalYearStatus.Active)
                    ?? FiscalYears.FirstOrDefault();
            }
            StatusMessage = Text("CompanyProfileLoaded");
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationService.Instance.TranslateMessage(ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadPortalAccountsAsync(Guid? preferredAccountId = null)
    {
        var accounts = await _portalAccountService.GetForCompanyAsync(_companyId);
        PortalAccounts.Clear();
        foreach (var account in accounts)
            PortalAccounts.Add(account);

        var accountId = preferredAccountId ?? SelectedPortalAccount?.Id;
        if (accountId.HasValue)
            SelectedPortalAccount = PortalAccounts.FirstOrDefault(account => account.Id == accountId.Value);
        else if (PortalAccounts.Count > 0)
            SelectedPortalAccount = PortalAccounts[0];
        else
            SelectedPortalAccount = null;
    }

    [RelayCommand]
    public void AddPortalAccount()
    {
        SelectedPortalAccount = null;
        PortalName = string.Empty;
        PortalUrl = string.Empty;
        PortalUsername = string.Empty;
        PortalPassword = string.Empty;
        PortalStatus = null;
    }

    [RelayCommand]
    public async Task SavePortalAccountAsync()
    {
        if (Company is null)
            return;

        try
        {
            var account = new CompanyPortalAccount
            {
                Id = SelectedPortalAccount?.Id ?? Guid.NewGuid(),
                CompanyId = Company.Id,
                PortalName = PortalName.Trim(),
                Url = PortalUrl.Trim(),
                Username = PortalUsername.Trim()
            };

            CompanyPortalAccount savedAccount;
            if (SelectedPortalAccount is null)
                savedAccount = await _portalAccountService.AddAsync(account, PortalPassword);
            else
                savedAccount = await _portalAccountService.UpdateAsync(account, PortalPassword);

            PortalStatus = Text("PortalAccountSaved");
            await LoadPortalAccountsAsync(savedAccount.Id);
        }
        catch (Exception ex)
        {
            PortalStatus = LocalizationService.Instance.TranslateMessage(ex.Message);
        }
    }

    [RelayCommand]
    public async Task DeletePortalAccountAsync()
    {
        if (SelectedPortalAccount is null)
            return;

        if (!_dialogs.Confirm(Text("PortalAccountDeleteConfirm")))
            return;

        try
        {
            await _portalAccountService.DeleteAsync(SelectedPortalAccount.Id);
            AddPortalAccount();
            await LoadPortalAccountsAsync();
        }
        catch (Exception ex)
        {
            PortalStatus = LocalizationService.Instance.TranslateMessage(ex.Message);
        }
    }

    [RelayCommand]
    public void CopyPortalUsername()
    {
        if (SelectedPortalAccount is null || string.IsNullOrWhiteSpace(PortalUsername))
            return;

        CopyPortalCredential(PortalUsername, "PortalUsernameCopied");
    }

    [RelayCommand]
    public void CopyPortalPassword()
    {
        if (SelectedPortalAccount is null || string.IsNullOrWhiteSpace(PortalPassword))
            return;

        CopyPortalCredential(PortalPassword, "PortalPasswordCopied");
    }

    private void CopyPortalCredential(string value, string successMessage)
    {
        try
        {
            Clipboard.SetText(value);
            PortalStatus = Text(successMessage);
        }
        catch (Exception ex)
        {
            PortalStatus = LocalizationService.Instance.TranslateMessage(ex.Message);
        }
    }

    public event Action<string, string, string, string, string>? OpenPortalRequested;

    [RelayCommand]
    public void OpenPortal()
    {
        if (SelectedPortalAccount is null)
        {
            PortalStatus = Text("PortalSelectAccount");
            return;
        }

        PortalSavedUsername = SelectedPortalAccount.Username ?? string.Empty;
        if (SelectedPortalAccount.ProtectedPassword is { Length: > 0 })
        {
            try
            {
                PortalSavedPassword = System.Text.Encoding.UTF8.GetString(_dataProtector.Unprotect(SelectedPortalAccount.ProtectedPassword));
            }
            catch
            {
                PortalSavedPassword = string.Empty;
            }
        }
        else
        {
            PortalSavedPassword = string.Empty;
        }

        OpenPortalRequested?.Invoke(
            SelectedPortalAccount.Url ?? string.Empty,
            SelectedPortalAccount.PortalName ?? string.Empty,
            PortalSavedUsername,
            PortalSavedPassword,
            Company?.DisplayName ?? string.Empty);

        PortalStatus = Text("PortalManualSignIn");
    }

    partial void OnSelectedPortalAccountChanged(CompanyPortalAccount? value)
    {
        if (value is null)
        {
            PortalPassword = string.Empty;
            return;
        }

        PortalName = value.PortalName;
        PortalUrl = value.Url;
        PortalUsername = value.Username;
        PortalPassword = UnprotectPortalPassword(value);
    }

    private string UnprotectPortalPassword(CompanyPortalAccount account)
    {
        if (account.ProtectedPassword is not { Length: > 0 }) return string.Empty;
        byte[]? passwordBytes = null;
        try
        {
            passwordBytes = _dataProtector.Unprotect(account.ProtectedPassword);
            return System.Text.Encoding.UTF8.GetString(passwordBytes);
        }
        catch
        {
            PortalStatus = Text("PortalPasswordCouldNotLoad");
            return string.Empty;
        }
        finally
        {
            if (passwordBytes is not null)
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private async Task LoadCompanyActivityAsync()
    {
        var operations = await _operationService.GetOperationsAsync(_companyId);
        Operations.Clear();
        foreach (var operation in operations.OrderByDescending(item => item.CreatedAtUtc))
            Operations.Add(operation);

        var taxReturns = await _taxReturnService.GetTaxReturnsAsync(_companyId);
        TaxReturns.Clear();
        foreach (var taxReturn in taxReturns.OrderBy(item => item.FilingDueDate))
            TaxReturns.Add(taxReturn);

        var fees = await _feeService.GetFeesAsync(_companyId);
        var operationsById = Operations.ToDictionary(operation => operation.Id);
        foreach (var fee in fees)
        {
            // Hydrate display-only relationships for the company profile without changing persisted data.
            if (fee.OperationId is Guid operationId && operationsById.TryGetValue(operationId, out var operation))
                fee.Operation = operation;
        }

        Fees.Clear();
        foreach (var fee in fees.OrderByDescending(item => item.FeeDate))
            Fees.Add(fee);

        var collections = await _collectionService.GetCollectionsAsync(_companyId);
        var feesById = fees.ToDictionary(fee => fee.Id);
        foreach (var collection in collections)
        {
            if (collection.FeeId is Guid feeId && feesById.TryGetValue(feeId, out var fee))
                collection.Fee = fee;
        }

        Collections.Clear();
        foreach (var collection in collections.OrderByDescending(item => item.CollectionDate))
            Collections.Add(collection);

        // The account balance includes only agreed/payable fees and active receipts allocated to those fees.
        // Draft and cancelled fees must not inflate the client's outstanding balance.
        var payableFees = fees
            .Where(fee => fee.Status is not FeeStatus.Cancelled and not FeeStatus.Draft)
            .ToArray();
        var payableFeeIds = payableFees.Select(fee => fee.Id).ToHashSet();
        TotalAgreedFees = payableFees.Sum(fee => fee.Amount);
        // Keep legacy company-level receipts in the account balance even when older records
        // were not allocated to a specific fee. New collections remain fee-linked by the service.
        TotalCollections = collections.Where(collection => !collection.IsReversed).Sum(collection => collection.AmountReceived);
        OutstandingBalance = TotalAgreedFees - TotalCollections;

        var feeTotalsByCurrency = payableFees
            .GroupBy(fee => string.IsNullOrWhiteSpace(fee.Currency) ? "EGP" : fee.Currency, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Sum(fee => fee.Amount), StringComparer.OrdinalIgnoreCase);
        var collectionTotalsByCurrency = collections
            .Where(collection => !collection.IsReversed)
            .GroupBy(collection =>
                collection.FeeId is Guid feeId && feesById.TryGetValue(feeId, out var linkedFee) &&
                !string.IsNullOrWhiteSpace(linkedFee.Currency)
                    ? linkedFee.Currency
                    : "EGP", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Sum(collection => collection.AmountReceived), StringComparer.OrdinalIgnoreCase);
        var currencyKeys = feeTotalsByCurrency.Keys
            .Union(collectionTotalsByCurrency.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(currency => currency, StringComparer.OrdinalIgnoreCase);
        var currencySummaries = currencyKeys.Select(currency =>
        {
            var agreed = feeTotalsByCurrency.GetValueOrDefault(currency);
            var collected = collectionTotalsByCurrency.GetValueOrDefault(currency);
            return (Currency: currency, Agreed: agreed, Collected: collected, Outstanding: agreed - collected);
        }).ToArray();
        TotalAgreedFeesDisplay = string.Join("  |  ", currencySummaries.Select(item => $"{item.Agreed:N2} {item.Currency}"));
        TotalCollectionsDisplay = string.Join("  |  ", currencySummaries.Select(item => $"{item.Collected:N2} {item.Currency}"));
        OutstandingBalanceDisplay = string.Join("  |  ", currencySummaries.Select(item => $"{item.Outstanding:N2} {item.Currency}"));

        AccountStatement.Clear();
        var statementItems = new List<(DateOnly Date, int Order, string Type, string Description, string? Reference, string Currency, decimal Debit, decimal Credit)>();
        foreach (var fee in payableFees)
        {
            statementItems.Add((
                fee.FeeDate,
                0,
                Text("AccountStatementFee"),
                fee.Description,
                fee.Operation?.Description,
                fee.Currency,
                fee.Amount,
                0m));
        }

        foreach (var collection in collections)
        {
            Fee? linkedFee = null;
            if (collection.FeeId is Guid feeId && feesById.TryGetValue(feeId, out var existingFee))
                linkedFee = existingFee;
            var description = linkedFee?.Description ?? Text("AccountStatementUnallocatedCollection");
            var currency = string.IsNullOrWhiteSpace(linkedFee?.Currency) ? "EGP" : linkedFee.Currency;
            // Keep the original receipt credit visible, then post a matching debit reversal when applicable.
            statementItems.Add((
                collection.CollectionDate,
                1,
                Text("AccountStatementCollection"),
                description,
                collection.ReceiptNumber,
                currency,
                0m,
                collection.AmountReceived));

            if (collection.IsReversed)
            {
                var reversalDate = collection.UpdatedAtUtc == default
                    ? collection.CollectionDate
                    : DateOnly.FromDateTime(collection.UpdatedAtUtc.ToLocalTime());
                statementItems.Add((
                    reversalDate,
                    2,
                    Text("AccountStatementReversal"),
                    description,
                    collection.ReceiptNumber,
                    currency,
                    collection.AmountReceived,
                    0m));
            }
        }

        var balancesByCurrency = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in statementItems.OrderBy(item => item.Date).ThenBy(item => item.Order))
        {
            var currency = string.IsNullOrWhiteSpace(item.Currency) ? "EGP" : item.Currency;
            var runningBalance = balancesByCurrency.GetValueOrDefault(currency) + item.Debit - item.Credit;
            balancesByCurrency[currency] = runningBalance;
            AccountStatement.Add(new CompanyAccountEntry
            {
                Date = item.Date,
                Type = item.Type,
                Description = item.Description,
                Reference = item.Reference ?? string.Empty,
                Currency = currency,
                Debit = item.Debit,
                Credit = item.Credit,
                Balance = runningBalance
            });
        }
    }

    [RelayCommand]
    public void PrintAccountStatement()
    {
        if (Company is null || AccountStatement.Count == 0)
        {
            _dialogs.Warning(Text("AccountStatementNoEntries"));
            return;
        }

        var entries = AccountStatement
            .Select(item => (item.Date, item.Type, item.Description, item.Reference, item.Currency, item.Debit, item.Credit, item.Balance))
            .ToArray();
        _dialogs.PrintCompanyAccountStatement(Company.DisplayName, entries);
    }

    [RelayCommand]
    public void OpenFolder()
    {
        if (Company is not null)
            OpenArchiveRequested?.Invoke(Company.Id);
    }

    [RelayCommand]
    public void OpenFolderOnDisk()
    {
        if (Company is null) return;

        try
        {
            ShellService.OpenFolder(Company.DocumentStoragePath);
            StatusMessage = string.Format(Text("ArchiveOpenedOnDisk"), Company.DisplayName);
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationService.Instance.TranslateMessage(ex.Message);
        }
    }

    [RelayCommand]
    public void OpenFinancials()
    {
        if (Company is not null)
            OpenFinancialsRequested?.Invoke(Company.Id, SelectedFiscalYear?.Id);
    }

    [RelayCommand]
    public void OpenFiscalYears()
    {
        if (Company is not null) OpenFiscalYearsRequested?.Invoke(Company.Id);
    }

    [RelayCommand]
    public void OpenOperations()
    {
        if (Company is not null)
            OpenOperationsRequested?.Invoke(Company.Id, SelectedFiscalYear?.Id);
    }

    [RelayCommand]
    public void OpenTaxReturns()
    {
        if (Company is not null)
            OpenTaxReturnsRequested?.Invoke(Company.Id, SelectedFiscalYear?.Id);
    }

    private void OnCultureChanged()
    {
        if (!IsLoading && Company is not null)
            StatusMessage = Text("CompanyProfileLoaded");
    }

    private static string Text(string key) => LocalizationService.Instance.GetString(key);
}


public sealed class CompanyAccountEntry
{
    public DateOnly Date { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
    public string Currency { get; init; } = "EGP";
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
    public decimal Balance { get; init; }
}
