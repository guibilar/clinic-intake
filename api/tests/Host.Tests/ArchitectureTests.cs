using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicIntake.Host.Tests;

public sealed class ArchitectureTests(DatabaseFixture database)
{
    /// <summary>A module reads data of another one through its interface, never through its tables.</summary>
    [Fact]
    public async Task Each_module_uses_only_its_own_schema()
    {
        await using var api = new ApiFactory(database.AppConnectionString);
        await using var scope = api.Services.CreateAsyncScope();
        var contexts = new[] { typeof(Modules.Access.AccessModule), typeof(Modules.Audit.AuditModule), typeof(Modules.Forms.FormsModule), typeof(Modules.Intake.IntakeModule), typeof(Modules.Integrations.IntegrationsModule) }
            .SelectMany(module => module.Assembly.GetTypes())
            .Where(type => type.IsSubclassOf(typeof(DbContext)))
            .Select(type => (DbContext)scope.ServiceProvider.GetRequiredService(type))
            .ToList();

        var schemas = contexts.Select(context =>
            Assert.Single(context.Model.GetEntityTypes().Select(entity => entity.GetSchema()).Distinct()));

        Assert.Equal(["access", "audit", "forms", "intake", "integrations"], schemas.Order());
        Assert.All(contexts, context => Assert.False(context.GetType().IsVisible));
    }

    [Fact]
    public void The_form_engine_depends_on_no_framework() => Assert.DoesNotContain(
        typeof(FormEngine.FormEvaluator).Assembly.GetReferencedAssemblies(),
        name => name.Name!.StartsWith("Microsoft.", StringComparison.Ordinal));
}
