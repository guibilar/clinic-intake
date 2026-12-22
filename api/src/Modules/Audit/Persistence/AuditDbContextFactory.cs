using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ClinicIntake.Modules.Audit.Persistence;

/// <summary>Used only by the <c>dotnet ef</c> tool. Adding a migration opens no connection.</summary>
internal sealed class AuditDbContextFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AuditDbContext>();
        AuditDbContext.Configure(options, "Host=localhost;Database=design_time");
        return new AuditDbContext(options.Options);
    }
}
