namespace ManagerStudentCaltholic.Models.Entities
{
    /// <summary>
    /// Lưu trữ bền vững ASP.NET Core Data Protection Key Ring trong PostgreSQL
    /// để phiên đăng nhập (ParishSessionCookie & Antiforgery) không bị mất khi recreate container / đổi VM.
    /// </summary>
    public class DataProtectionKeyRecord
    {
        public int Id { get; set; }
        public string? FriendlyName { get; set; }
        public string Xml { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
