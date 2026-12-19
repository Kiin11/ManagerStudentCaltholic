using ManagerStudentCaltholic.Models.DTOs;
using ManagerStudentCaltholic.Models.Entities;

namespace ManagerStudentCaltholic.Interface.Services
{
    public interface IPopupBannerCacheService
    {
        /// <summary>
        /// Kiểm tra và mở luồng đọc ảnh banner từ đĩa local (ưu tiên cache chiến dịch PrivateUploads/popup_banner_cache,
        /// sau đó đến LocalFallbackPath). Trả về null nếu không có bản local (để Controller fallback sang Google Drive).
        /// </summary>
        CloudDownloadResult? TryOpenLocalBanner(CloudMediaFile media);

        /// <summary>
        /// Job chạy mỗi ngày lúc 00:00 (UTC+7) hoặc khi BĐH cập nhật chiến dịch:
        /// - Tải về local toàn bộ ảnh của các chiến dịch đang hiệu lực trong ngày.
        /// - Với ảnh thuộc chiến dịch đã qua / chưa tới ngày / đã tắt: kiểm tra Google Drive đã lưu chưa;
        ///   nếu chưa có thì đẩy lên Drive thành công rồi mới xóa bản local.
        /// </summary>
        Task<PopupBannerSyncReportDto> SyncDailyBannerCacheAsync();

        /// <summary>
        /// Xóa ngay các bản sao local của một ảnh banner (popup_banner_cache và LocalFallbackPath).
        /// Không xóa trên Google Drive (việc xóa trên Drive do job 02:00 sáng thực hiện).
        /// </summary>
        bool DeleteLocalBannerFiles(CloudMediaFile media);

        /// <summary>
        /// Job chạy mỗi ngày lúc 02:00 sáng (UTC+7): xóa vật lý trên Google Drive đối với các ảnh banner
        /// đã bị xóa mềm (IsDeleted = true) và còn lưu ExternalFileId, sau đó xóa ExternalFileId trong DB.
        /// </summary>
        Task<int> PurgeDeletedBannersFromDriveAsync();
    }
}
