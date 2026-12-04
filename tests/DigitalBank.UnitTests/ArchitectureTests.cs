using System.Reflection;

namespace DigitalBank.UnitTests;

/// <summary>Enforces the Clean Architecture dependency rule (docs/ARCHITECTURE.md).</summary>
public class ArchitectureTests
{
    private static readonly Assembly Domain = typeof(DigitalBank.Domain.Common.Money).Assembly;
    private static readonly Assembly Application = typeof(DigitalBank.Application.DependencyInjection).Assembly;

    private static string[] References(Assembly a) => a.GetReferencedAssemblies().Select(r => r.Name!).ToArray();

    [Fact]
    public void Domain_has_no_dependencies_on_other_layers_or_frameworks() =>
        Assert.DoesNotContain(References(Domain), r =>
            r.StartsWith("DigitalBank.", StringComparison.Ordinal) || r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
            r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) || r.StartsWith("Npgsql", StringComparison.Ordinal));

    [Fact]
    public void Application_does_not_depend_on_infrastructure_api_or_database_driver() =>
        Assert.DoesNotContain(References(Application), r =>
            r is "DigitalBank.Infrastructure" or "DigitalBank.Api" || r.StartsWith("Npgsql", StringComparison.Ordinal) ||
            r.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));

    [Fact]
    public void Money_and_balances_are_never_floating_point()
    {
        var offenders = Domain.GetTypes().Concat(Application.GetTypes())
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => (t, p)))
            .Where(x => (x.p.PropertyType == typeof(double) || x.p.PropertyType == typeof(float) ||
                         x.p.PropertyType == typeof(double?) || x.p.PropertyType == typeof(float?)))
            .Select(x => $"{x.t.Name}.{x.p.Name}")
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Account_balance_has_no_public_setter()
    {
        var balance = typeof(DigitalBank.Domain.Accounts.Account).GetProperty(nameof(DigitalBank.Domain.Accounts.Account.Balance))!;
        Assert.False(balance.SetMethod?.IsPublic ?? false);
    }
}
