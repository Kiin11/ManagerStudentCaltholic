using System.Reflection;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class RoadmapLowPriorityTests
{
    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public FakeHostEnvironment(string environmentName) => EnvironmentName = environmentName;
        public string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "ManagerStudentCaltholic";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task ParishDbContext_SaveChangesAsync_NormalizesStudentCodeToUppercase()
    {
        var options = new DbContextOptionsBuilder<ParishDbContext>()
            .UseInMemoryDatabase(databaseName: nameof(ParishDbContext_SaveChangesAsync_NormalizesStudentCodeToUppercase))
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new ParishDbContext(options);

        var student = new Student
        {
            StudentCode = "  bd2026a  ",
            FirstName = "Nguyễn Văn",
            LastName = "An",
            DateOfBirth = new DateTime(2012, 1, 1),
            IsActive = true
        };

        db.Students.Add(student);
        await db.SaveChangesAsync();
        Assert.Equal("BD2026A", student.StudentCode);

        student.StudentCode = " rl2026b ";
        await db.SaveChangesAsync();
        Assert.Equal("RL2026B", student.StudentCode);
    }

    [Fact]
    public void DataProtectionKeysPath_UsesConfiguredPath_AndAvoidsAppRootDirectory()
    {
        var customPath = "/custom/secure/dp-keys";
        var customConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:DataProtectionKeysPath"] = customPath
            })
            .Build();

        var method = typeof(ServiceCollectionExtensions).GetMethod(
            "ResolveDataProtectionKeysPath",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var customResolved = (string)method!.Invoke(null, new object?[] { customConfig, new FakeHostEnvironment(Environments.Production) })!;
        Assert.Equal(customPath, customResolved);

        var defaultPath = (string)method.Invoke(null, new object?[] { new ConfigurationBuilder().Build(), new FakeHostEnvironment(Environments.Development) })!;
        var appRoot = Path.GetFullPath(Directory.GetCurrentDirectory());
        var resolvedFull = Path.GetFullPath(defaultPath);

        Assert.False(
            resolvedFull.StartsWith(appRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(resolvedFull, appRoot, StringComparison.OrdinalIgnoreCase),
            $"Expected DataProtection keys path '{resolvedFull}' to be outside app root '{appRoot}'.");
    }
}
