using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace ManagerStudentCaltholic.Middlewares
{
    public class SecurityHeadersMiddleware
    {
        public const string CspNonceItemKey = "CspNonce";

        private readonly RequestDelegate _next;
        private readonly bool _enforceStrictCsp;

        public SecurityHeadersMiddleware(RequestDelegate next, IConfiguration? configuration = null)
        {
            _next = next;
            _enforceStrictCsp = configuration?.GetValue<bool>("SecurityHeaders:EnforceStrictCsp") ?? false;
        }

        public static string? GetCspNonce(HttpContext context) =>
            context.Items.TryGetValue(CspNonceItemKey, out var value) ? value as string : null;

        public async Task InvokeAsync(HttpContext context)
        {
            var headers = context.Response.Headers;

            // 1. Ngăn chặn trang web bị nhúng vào iframe bên ngoài (Chống Clickjacking)
            headers["X-Frame-Options"] = "SAMEORIGIN";

            // 2. Ngăn chặn trình duyệt tự ý phỏng đoán MIME type
            headers["X-Content-Type-Options"] = "nosniff";

            // 3. Kích hoạt bộ lọc XSS tích hợp của trình duyệt cũ
            headers["X-XSS-Protection"] = "1; mode=block";

            // 4. Kiểm soát thông tin Referrer gửi sang domain khác
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

            // 5. SEC-11 FIX: Chỉ cấp quyền Camera cho chính domain của ứng dụng (phục vụ Quét QR Điểm danh)
            // và khóa toàn bộ quyền nhạy cảm không sử dụng (Microphone, Geolocation, USB, Payment)
            headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=(), payment=(), usb=()";

            // 6. SEC-03 / SEC-11 FIX: Sinh CSP Nonce 128-bit theo từng request.
            // Khi EnforceStrictCsp = true: áp đặt CSP nghiêm ngặt dùng 'nonce-...' (loại bỏ hoàn toàn 'unsafe-inline').
            // Khi EnforceStrictCsp = false: giữ CSP tương thích UI hiện tại và phát kèm Report-Only nghiêm ngặt dùng nonce để theo dõi lộ trình tách inline script/handler.
            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            context.Items[CspNonceItemKey] = nonce;

            var strictCsp =
                "default-src 'self'; " +
                $"script-src 'self' 'nonce-{nonce}' https://cdn.jsdelivr.net; " +
                $"style-src 'self' 'nonce-{nonce}' https://cdn.jsdelivr.net; " +
                "img-src 'self' data: blob: https:; " +
                "font-src 'self' data: https://cdn.jsdelivr.net; " +
                "connect-src 'self' https://cdn.jsdelivr.net; " +
                "media-src 'self' blob:; " +
                "object-src 'none'; " +
                "base-uri 'self'; " +
                "form-action 'self'; " +
                "frame-ancestors 'self';";

            if (_enforceStrictCsp)
            {
                headers["Content-Security-Policy"] = strictCsp;
            }
            else
            {
                headers["Content-Security-Policy"] =
                    "default-src 'self'; " +
                    "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
                    "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
                    "img-src 'self' data: blob: https:; " +
                    "font-src 'self' data: https://cdn.jsdelivr.net; " +
                    "connect-src 'self' https://cdn.jsdelivr.net; " +
                    "media-src 'self' blob:; " +
                    "object-src 'none'; " +
                    "base-uri 'self'; " +
                    "form-action 'self'; " +
                    "frame-ancestors 'self';";

                headers["Content-Security-Policy-Report-Only"] = strictCsp;
            }

            // 7. Ẩn header nhận diện máy chủ
            headers.Remove("Server");
            headers.Remove("X-Powered-By");

            await _next(context);
        }
    }
}