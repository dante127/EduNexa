using System.Reflection;
using NetArchTest.Rules;
using Xunit;

namespace SchoolOS.Tests;

/// <summary>
/// Enforces the layering rules from docs/architecture.md §2: dependencies point inward
/// (Api → Infrastructure → Application → Domain) and the Domain project references nothing.
/// These fail the build when a module boundary is crossed by accident.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly DomainAssembly = typeof(Domain.Structure.AcademicYear).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(Application.Common.IAppDbContext).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(Infrastructure.Persistence.AppDbContext).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    [Fact]
    public void Domain_ShouldNotDependOnOtherProjects()
    {
        var result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "SchoolOS.Application",
                "SchoolOS.Infrastructure",
                "SchoolOS.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Domain_ShouldNotDependOnInfrastructureLibraries()
    {
        var result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "Npgsql",
                "MediatR",
                "FluentValidation")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Application_ShouldNotDependOnInfrastructureOrApi()
    {
        var result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny("SchoolOS.Infrastructure", "SchoolOS.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Infrastructure_ShouldNotDependOnApi()
    {
        var result = Types.InAssembly(InfrastructureAssembly)
            .ShouldNot()
            .HaveDependencyOn("SchoolOS.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    [Fact]
    public void Controllers_ShouldNotReferenceEfCoreOrEntities()
    {
        // Controllers are thin: bind → dispatch → map (docs/architecture.md §2).
        var result = Types.InAssembly(ApiAssembly)
            .That()
            .HaveNameEndingWith("Controller")
            .ShouldNot()
            .HaveDependencyOnAny(
                "Microsoft.EntityFrameworkCore",
                "SchoolOS.Infrastructure.Persistence",
                "SchoolOS.Domain")
            .GetResult();

        Assert.True(result.IsSuccessful, Describe(result));
    }

    private static string Describe(TestResult result) =>
        result.FailingTypeNames is { Count: > 0 }
            ? "Violating types: " + string.Join(", ", result.FailingTypeNames)
            : "Architecture rule violated.";
}
