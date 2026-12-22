using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ClinicIntake.Modules.Forms.Persistence;

/// <summary>Used only by the <c>dotnet ef</c> tool. Adding a migration opens no connection.</summary>
internal sealed class FormsDbContextFactory : IDesignTimeDbContextFactory<FormsDbContext>
{
    public FormsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<FormsDbContext>();
        FormsDbContext.Configure(options, "Host=localhost;Database=design_time");
        return new FormsDbContext(options.Options);
    }
}
