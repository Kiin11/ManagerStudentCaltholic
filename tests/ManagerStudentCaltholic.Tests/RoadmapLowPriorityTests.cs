using System.Reflection;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Extensions;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

    [Fact]
    public async Task DataProtectionKeys_PersistInDatabase_AndDecryptAcrossContainerRestart()
    {
        var dbName = nameof(DataProtectionKeys_PersistInDatabase_AndDecryptAcrossContainerRestart);
        var tempDir1 = Path.Combine(Path.GetTempPath(), $"parish-dp-r1-{Guid.NewGuid():N}");
        var tempDir2 = Path.Combine(Path.GetTempPath(), $"parish-dp-r2-{Guid.NewGuid():N}");
        var sharedRoot = new Microsoft.EntityFrameworkCore.Storage.InMemoryDatabaseRoot();

        try
        {
            const string purpose = "ParishSessionCookie.Test";
            const string plainPayload = "parish-session-payload-2026";
            string protectedPayload;

            // Container #1: sinh khóa & lưu thẳng vào bảng DataProtectionKeys trong DB
            {
                var config1 = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Security:DataProtectionKeysPath"] = tempDir1
                    })
                    .Build();

                var services1 = new ServiceCollection();
                services1.AddLogging();
                services1.AddDbContext<ParishDbContext>(opts => opts.UseInMemoryDatabase(dbName, sharedRoot));
                services1.AddStrictSecurityConfigurations(config1, new FakeHostEnvironment(Environments.Production));

                await using var sp1 = services1.BuildServiceProvider();
                var protector1 = sp1.GetRequiredService<IDataProtectionProvider>().CreateProtector(purpose);
                protectedPayload = protector1.Protect(plainPayload);

                using var scope1 = sp1.CreateScope();
                var db1 = scope1.ServiceProvider.GetRequiredService<ParishDbContext>();
                var keyCount = await db1.DataProtectionKeys.CountAsync();
                Assert.True(keyCount >= 1, "Expected at least 1 DataProtection key persisted in database.");
            }

            // Container #2: hoàn toàn mới, thư mục temp rỗng khác hoàn toàn (mô phỏng recreate container / đổi VM)
            {
                var config2 = new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Security:DataProtectionKeysPath"] = tempDir2
                    })
                    .Build();

                var services2 = new ServiceCollection();
                services2.AddLogging();
                services2.AddDbContext<ParishDbContext>(opts => opts.UseInMemoryDatabase(dbName, sharedRoot));
                services2.AddStrictSecurityConfigurations(config2, new FakeHostEnvironment(Environments.Production));

                await using var sp2 = services2.BuildServiceProvider();
                var protector2 = sp2.GetRequiredService<IDataProtectionProvider>().CreateProtector(purpose);
                var unprotected = protector2.Unprotect(protectedPayload);

                Assert.Equal(plainPayload, unprotected);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir1)) Directory.Delete(tempDir1, recursive: true);
            if (Directory.Exists(tempDir2)) Directory.Delete(tempDir2, recursive: true);
        }
    }
}
