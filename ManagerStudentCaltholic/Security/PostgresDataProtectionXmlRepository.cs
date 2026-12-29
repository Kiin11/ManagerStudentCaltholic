using System.Xml.Linq;
using ManagerStudentCaltholic.Data;
using ManagerStudentCaltholic.Models.Entities;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ManagerStudentCaltholic.Security
{
    /// <summary>
    /// Kho lưu trữ ASP.NET Core DataProtection Key Ring trên PostgreSQL (thông qua ParishDbContext).
    /// Giúp phiên đăng nhập không bị mất khi deploy, recreate container hoặc chuyển đổi VM.
    /// Tự động fallback sang FileSystemXmlRepository (nếu được truyền vào) khi DB tạm thời không khả dụng.
    /// </summary>
    public sealed class PostgresDataProtectionXmlRepository : IXmlRepository
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<PostgresDataProtectionXmlRepository> _logger;
        private readonly IXmlRepository? _fallbackRepository;

        public PostgresDataProtectionXmlRepository(
            IServiceScopeFactory scopeFactory,
            ILogger<PostgresDataProtectionXmlRepository> logger,
            IXmlRepository? fallbackRepository = null)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _fallbackRepository = fallbackRepository;
        }

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetService<ParishDbContext>();
                if (db == null)
                {
                    return _fallbackRepository?.GetAllElements() ?? Array.Empty<XElement>();
                }

                var xmlList = db.DataProtectionKeys
                    .AsNoTracking()
                    .OrderBy(k => k.Id)
                    .Select(k => k.Xml)
                    .ToList();

                // Di trú tự động 1 lần các khóa cũ từ filesystem sang PostgreSQL để không ngắt phiên đăng nhập đang hoạt động
                if (xmlList.Count == 0 && _fallbackRepository != null)
                {
                    var legacyElements = _fallbackRepository.GetAllElements();
                    if (legacyElements.Count > 0)
                    {
                        foreach (var el in legacyElements)
                        {
                            var friendlyName = el.Attribute("id")?.Value;
                            var rawXml = el.ToString(SaveOptions.DisableFormatting);
                            db.DataProtectionKeys.Add(new DataProtectionKeyRecord
                            {
                                FriendlyName = friendlyName,
                                Xml = rawXml,
                                CreatedAtUtc = DateTime.UtcNow
                            });
                            xmlList.Add(rawXml);
                        }

                        db.SaveChanges();
                        _logger.LogInformation("[DataProtection] Đã di trú {Count} khóa cũ từ filesystem sang PostgreSQL.", legacyElements.Count);
                    }
                }

                var parsed = new List<XElement>(xmlList.Count);
                foreach (var xml in xmlList)
                {
                    if (!string.IsNullOrWhiteSpace(xml))
                    {
                        parsed.Add(XElement.Parse(xml, LoadOptions.None));
                    }
                }

                return parsed;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[DataProtection] Không thể đọc khóa từ PostgreSQL, chuyển sang kho dự phòng filesystem.");
                return _fallbackRepository?.GetAllElements() ?? Array.Empty<XElement>();
            }
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            if (element == null) throw new ArgumentNullException(nameof(element));

            var rawXml = element.ToString(SaveOptions.DisableFormatting);
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetService<ParishDbContext>();
                if (db == null)
                {
                    _fallbackRepository?.StoreElement(element, friendlyName);
                    return;
                }

                db.DataProtectionKeys.Add(new DataProtectionKeyRecord
                {
                    FriendlyName = friendlyName,
                    Xml = rawXml,
                    CreatedAtUtc = DateTime.UtcNow
                });
                db.SaveChanges();
                _logger.LogInformation("[DataProtection] Đã lưu khóa mới '{FriendlyName}' vào PostgreSQL.", friendlyName);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[DataProtection] Không thể lưu khóa '{FriendlyName}' vào PostgreSQL, lưu tạm sang filesystem.", friendlyName);
                _fallbackRepository?.StoreElement(element, friendlyName);
            }
        }
    }
}
