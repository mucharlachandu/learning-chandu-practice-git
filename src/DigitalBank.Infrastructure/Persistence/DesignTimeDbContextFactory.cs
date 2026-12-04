using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DigitalBank.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> to create migrations; no database connection is opened.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<BankDbContext>
{
    public BankDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<BankDbContext>()
            .UseNpgsql("Host=localhost;Database=digitalbank_design")
            .UseSnakeCaseNamingConvention()
            .Options);
}
