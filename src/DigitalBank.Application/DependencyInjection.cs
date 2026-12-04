using DigitalBank.Application.Accounts;
using DigitalBank.Application.Administration;
using DigitalBank.Application.Cards;
using DigitalBank.Application.Common;
using DigitalBank.Application.Customers;
using DigitalBank.Application.Ledger;
using DigitalBank.Application.Loans;
using DigitalBank.Application.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBank.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<AuditWriter>();
        services.AddScoped<Notifier>();
        services.AddScoped<NotificationQueries>();
        services.AddScoped<CustomerService>();
        services.AddScoped<AccountAccess>();
        services.AddScoped<AccountService>();
        services.AddScoped<TransactionQueries>();
        services.AddScoped<LedgerService>();
        services.AddScoped<CardService>();
        services.AddScoped<LoanService>();
        services.AddScoped<AdminQueries>();
        return services;
    }
}
