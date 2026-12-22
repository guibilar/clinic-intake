using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ClinicIntake.Modules.Intake.Persistence;

/// <summary>Used only by the <c>dotnet ef</c> tool. Adding a migration opens no connection.</summary>
internal sealed class IntakeDbContextFactory : IDesignTimeDbContextFactory<IntakeDbContext>
{
    public IntakeDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IntakeDbContext>();
        IntakeDbContext.Configure(options, "Host=localhost;Database=design_time");
        return new IntakeDbContext(options.Options);
    }
}
