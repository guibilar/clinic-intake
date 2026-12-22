using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ClinicIntake.Modules.Access.Persistence;

/// <summary>Used only by the <c>dotnet ef</c> tool. Adding a migration opens no connection.</summary>
internal sealed class AccessDbContextFactory : IDesignTimeDbContextFactory<AccessDbContext>
{
    public AccessDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AccessDbContext>();
        AccessDbContext.Configure(options, "Host=localhost;Database=design_time");
        return new AccessDbContext(options.Options);
    }
}
