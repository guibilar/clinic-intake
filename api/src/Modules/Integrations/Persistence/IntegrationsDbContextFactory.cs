using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ClinicIntake.Modules.Integrations.Persistence;

/// <summary>Used only by the <c>dotnet ef</c> tool. Adding a migration opens no connection.</summary>
internal sealed class IntegrationsDbContextFactory : IDesignTimeDbContextFactory<IntegrationsDbContext>
{
    public IntegrationsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IntegrationsDbContext>();
        IntegrationsDbContext.Configure(options, "Host=localhost;Database=design_time");
        return new IntegrationsDbContext(options.Options);
    }
}
