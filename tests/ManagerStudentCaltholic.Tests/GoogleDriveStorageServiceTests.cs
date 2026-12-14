using System.Net;
using Google;
using Google.Apis.Requests;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Models.Options;
using ManagerStudentCaltholic.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace ManagerStudentCaltholic.Tests;

public class GoogleDriveStorageServiceTests
{
    private sealed class StubWebHostEnvironment(string contentRootPath) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "ManagerStudentCaltholic";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = contentRootPath;
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static GoogleApiException CreateGoogleApiException(
        HttpStatusCode statusCode,
        string message,
        string? reason = null)
    {
        var ex = new GoogleApiException("drive", message)
        {
            HttpStatusCode = statusCode
        };

        if (!string.IsNullOrWhiteSpace(reason))
        {
            ex.Error = new RequestError
            {
                Code = (int)statusCode,
                Message = message,
                Errors = new List<SingleError>
                {
                    new() { Reason = reason, Message = message }
                }
            };
        }

        return ex;
    }

    [Fact]
    public void IsNonRetryableDriveException_ReturnsTrue_ForServiceAccountStorageQuotaExceeded()
    {
        var ex = CreateGoogleApiException(
            HttpStatusCode.Forbidden,
            "Service Accounts do not have storage quota.",
            "storageQuotaExceeded");

        Assert.True(GoogleDriveStorageService.IsServiceAccountStorageQuotaExceeded(ex));
        Assert.True(GoogleDriveStorageService.IsNonRetryableDriveException(ex));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "rateLimitExceeded")]
    [InlineData(HttpStatusCode.Forbidden, "userRateLimitExceeded")]
    [InlineData(HttpStatusCode.TooManyRequests, null)]
    [InlineData(HttpStatusCode.ServiceUnavailable, null)]
    public void IsNonRetryableDriveException_ReturnsFalse_ForTransientErrors(
        HttpStatusCode statusCode,
        string? reason)
    {
        var ex = CreateGoogleApiException(statusCode, "Transient error", reason);

        Assert.False(GoogleDriveStorageService.IsNonRetryableDriveException(ex));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public void IsNonRetryableDriveException_ReturnsTrue_ForPermanentClientErrors(HttpStatusCode statusCode)
    {
        var ex = CreateGoogleApiException(statusCode, "Permanent error");

        Assert.True(GoogleDriveStorageService.IsNonRetryableDriveException(ex));
    }

    [Fact]
    public async Task GetHealthStatusAsync_ReportsWarning_WhenServiceAccountWithoutSharedDrive()
    {
        var tempDir = Directory.CreateTempSubdirectory("gdrive_test_");
        try
        {
            var keyFile = Path.Combine(tempDir.FullName, "sa.json");
            await File.WriteAllTextAsync(keyFile, "{}");

            var dbOptions = new DbContextOptionsBuilder<ParishDbContext>()
                .UseInMemoryDatabase(nameof(GetHealthStatusAsync_ReportsWarning_WhenServiceAccountWithoutSharedDrive))
                .Options;
            await using var db = new ParishDbContext(dbOptions);

            var options = Options.Create(new GoogleDriveOptions
            {
                Enabled = true,
                ServiceAccountKeyPath = keyFile,
                RootFolderId = "personal-drive-folder-id",
                SharedDriveId = ""
            });

            var service = new GoogleDriveStorageService(
                db,
                options,
                new StubWebHostEnvironment(tempDir.FullName),
                new MemoryCache(new MemoryCacheOptions()),
                NullLogger<GoogleDriveStorageService>.Instance);

            var health = await service.GetHealthStatusAsync();

            Assert.Equal("ServiceAccount", health.AuthMode);
            Assert.False(health.IsSharedDriveConfigured);
            Assert.False(string.IsNullOrWhiteSpace(health.ConfigurationWarning));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task GetHealthStatusAsync_HasNoWarning_WhenOAuth2Configured()
    {
        var tempDir = Directory.CreateTempSubdirectory("gdrive_oauth_test_");
        try
        {
            var dbOptions = new DbContextOptionsBuilder<ParishDbContext>()
                .UseInMemoryDatabase(nameof(GetHealthStatusAsync_HasNoWarning_WhenOAuth2Configured))
                .Options;
            await using var db = new ParishDbContext(dbOptions);

            var options = Options.Create(new GoogleDriveOptions
            {
                Enabled = true,
                OAuthClientId = "client-id",
                OAuthClientSecret = "client-secret",
                OAuthRefreshToken = "refresh-token",
                RootFolderId = "personal-drive-folder-id"
            });

            var service = new GoogleDriveStorageService(
                db,
                options,
                new StubWebHostEnvironment(tempDir.FullName),
                new MemoryCache(new MemoryCacheOptions()),
                NullLogger<GoogleDriveStorageService>.Instance);

            var health = await service.GetHealthStatusAsync();

            Assert.Equal("OAuth2", health.AuthMode);
            Assert.True(health.IsServiceAccountKeyFound);
            Assert.Null(health.ConfigurationWarning);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
