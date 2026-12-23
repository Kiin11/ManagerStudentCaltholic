# ManagerStudentCaltholic

**Hệ thống Quản lý Thiếu Nhi Thánh Thể — Giáo xứ Phú Trung**  
Ứng dụng web monolith xây dựng trên **.NET 8 / ASP.NET Core MVC (C# 12)**, sử dụng PostgreSQL, Redis, Hangfire, PWA/IndexedDB và lưu trữ đám mây Google Drive.

> **Tách biệt kho mã nguồn & hạ tầng:** Kho này chỉ chứa **source code ứng dụng & `Dockerfile`**. Toàn bộ cấu hình triển khai Production/Staging (`docker-compose.yml`, Nginx, `.env`, bộ 6 script vận hành) được quản lý riêng trong kho private **`parish-infra-config`**.

---

## 1. Các phân hệ chính

- **Quản lý Hồ sơ & Lớp học:** Lý lịch thiếu nhi, phân bổ lớp theo niên khóa, kết chuyển năm học & lưu vết mã cũ (`StudentCodeHistories`), import/export Excel.
- **Điểm danh QR tốc độ cao & Offline-first:** Quét QR nạp vào Redis (`O(1)`) kết hợp Write-Behind / Write-Through xuống PostgreSQL, hỗ trợ PWA offline qua IndexedDB, đồng bộ idempotent và giải quyết khiếu nại điểm danh.
- **Học vụ & Sổ điểm:** Cấu hình cột điểm động, công thức tính điểm qua `NCalc`, mẫu chấm điểm chuyên cần, xếp loại và xét lên lớp.
- **Sổ bộ Bí tích (Sacraments):** Theo dõi 4 mốc Bí tích (Rửa tội, Rước lễ lần đầu, Thêm sức, Bao đồng) và tạo tờ trình phê duyệt.
- **Chiến dịch Đi Lễ (Mass Campaigns):** Theo dõi chuỗi đi lễ liên tục (Streak) theo đợt thi đua phụng vụ.
- **Cổng Tra cứu Công khai (`/TraCuu`) & Tra cứu 360° Nội bộ (`/Home/Index`):** Phụ huynh tra cứu chuyên cần, gửi đơn xin phép/báo sai sót; GLV/BĐH tra cứu nhanh 4 chế độ xem với cache Redis 5 phút.
- **In-App Popup Banner & Đổi ảnh nền:** Lập lịch banner theo tuần/mùa (UTC+7), đồng bộ cache ảnh về đĩa cục bộ hàng ngày.
- **Giao diện Đa nền tảng (Mobile-First UI & PWA):** Tự động rẽ nhánh `@if (isMobile)` phía server, Bottom Nav 5 phân khu, hỗ trợ Safe Area Inset iOS/Android và cài đặt PWA.
- **Lưu trữ Đám mây Google Drive & Backjob Log:** Upload Resumable (hỗ trợ OAuth2 Refresh Token hoặc Service Account JSON), tối ưu ảnh WebP (`SixLabors.ImageSharp`), nén GZip & đẩy log Serilog định kỳ lên Drive, fallback an toàn xuống `PrivateUploads/cloud_fallback`.
- **Quản trị, Phân quyền & Giám sát:** Phân quyền theo vai trò (`Admin`, `SpiritualDirector`, `ExecutiveBoard`, `BranchHead`, `Teacher`, `ProbationaryTeacher`), phân quyền động (`FeaturePermissionRules`), Hangfire Dashboard (`/Admin/Hangfire`), Healthcheck (`/health`) và Audit Log.

---

## 2. Công nghệ cốt lõi

| Tầng | Công nghệ / Thư viện |
|---|---|
| **Runtime & Web** | .NET 8 (`net8.0`), C# 12, ASP.NET Core MVC & Razor Views |
| **Database & ORM** | PostgreSQL + Entity Framework Core 8 (`Npgsql.EntityFrameworkCore.PostgreSQL`) |
| **Caching & Resilience** | Redis (`StackExchange.Redis`) + Circuit Breaker 30s tự fallback `IMemoryCache` |
| **Background Jobs** | Hangfire (`Hangfire.PostgreSql`) + `BackgroundService` |
| **Logging** | Serilog (Console + rolling file + upload GZip lên Google Drive) |
| **Frontend & PWA** | Bootstrap 5.3, Bootstrap Icons, Vanilla JS, `Html5Qrcode`, IndexedDB, Chart.js |
| **Cloud & Tiện ích** | `Google.Apis.Drive.v3`, `SixLabors.ImageSharp`, `ClosedXML`, `QRCoder`, `NCalc`, `PdfPig` |
| **Deployment** | Docker (`aspnet:8.0-alpine`, `< 250 MB` mục tiêu), GHCR, Docker Compose, Nginx |

---

## 3. Chạy & Phát triển cục bộ (Local Development)

> **Bảo mật:** Không bao giờ commit `appsettings.Development.json`, mật khẩu DB, JWT Secret, hoặc token Google Drive lên Git.

```powershell
# Khôi phục package & build
dotnet restore
dotnet build

# Chạy ứng dụng ở môi trường Development
dotnet run --project ManagerStudentCaltholic

# Chạy unit/integration tests
dotnet test
```

---

## 4. Quản lý Database Migration (EF Core) & SQL Scripts (`script/`)

### 4.1. EF Core Migration

```powershell
# Tạo bản migration mới
dotnet ef migrations add <TenMigration> --project ManagerStudentCaltholic

# Cách 1: Cập nhật DB bằng connection string chỉ định trực tiếp
dotnet ef database update --project ManagerStudentCaltholic --connection "<connection_string>"

# Cách 2: Cập nhật DB theo appsettings.Development.json cục bộ
dotnet ef database update --project ManagerStudentCaltholic
```

### 4.2. Quy chuẩn SQL Script trong thư mục `script/`

- **Tên file:** `{yyyyMMdd}_{TenBang_Hoac_ChucNang}.sql` (ví dụ: `20261120_Users_Classes_Students_Phase6.sql`).
- **Tương thích PostgreSQL / pgAdmin:** Chạy trực tiếp được trên pgAdmin Query Tool (không dùng meta-command `psql` như `\c`, `\i`, `\set`), ưu tiên idempotent (`IF NOT EXISTS`, `DO $$ BEGIN ... END $$;`), đặt định danh EF Core trong ngoặc kép `"..."`.

---

## 5. Chuẩn đặt tên Docker Image & Quy trình Build / Push (GHCR)

Theo dõi lịch sử build & deploy tại `So_Quan_Ly_Docker_Image_QLGL.xlsx` (worksheet **`Image Build Log 2027`**).

### 5.1. Quy chuẩn Tag mới (`parish-app`)

- **Repository OCI:** `ghcr.io/kiin11/parish-app:<TAG>`
- **Bản chính (Main Release):** `parish-app:{YY}.{MM}.{v-main}` — ví dụ: `26.12.1`, `27.01.1`
- **Bản cập nhật chuyên biệt (Patch):** `parish-app:{YY}.{MM}.{v-main}.{type}.{v-sau}` — ví dụ: `27.01.1.sec.1`, `27.01.1.hf.1`
  - `YY`: 2 số cuối năm; `MM`: tháng `01`–`12`; `v-main`: tăng từ `1`, reset mỗi tháng mới.
  - `{type}` (nếu gộp nhiều mục đích, chọn 1 mã theo thứ tự ưu tiên): **`sec` > `hf` > `perf` > `inf`**.
  - `v-sau`: tăng từ `1`, reset về `1` khi đổi `v-main` hoặc đổi `{type}`.
- **Regex validate tag:**
  ```regex
  ^[0-9]{2}\.(0[1-9]|1[0-2])\.[1-9][0-9]*(\.(hf|sec|perf|inf)\.[1-9][0-9]*)?$
  ```
- **Sắp xếp phiên bản trong shell:** Luôn dùng `sort -V` (không dùng `sort` theo bảng chữ cái).

### 5.2. Build & Push lên GHCR

**Cách 1 — GitHub Actions (Không cần cài Docker trên máy):**

Mở tab **Actions** trên GitHub -> chọn workflow **Build and Push Docker Image to GHCR** (`.github/workflows/build-push-ghcr.yml`) -> **Run workflow** và nhập `month` (để trống = tháng hiện tại), `v_main`, `type` (`none`/`sec`/`hf`/`perf`/`inf`), `v_sau` (nếu có patch).

**Cách 2 — Local Script (`scripts/build-push.ps1` / `scripts/build-push.sh`):**

| Tham số mới (`ps1` / `sh`) | Alias tương thích cũ | Mặc định | Ghi chú |
|---|---|---|---|
| `-Year` / `--year` | — | Năm hiện tại (`YY`) | 2 chữ số (vd: `26`, `27`) |
| `-Month` / `--month` | `-Phase` / `--phase` | Tháng hiện tại (`MM`) | `01`–`12` (tự đệm `0` nếu nhập `1`–`9`) |
| `-Main` / `--main` | `-Number`, `-VMain` / `--number`, `--v-main` | `1` | Số nguyên `>= 1` |
| `-Type` / `--type` | — | *(trống — Main Release)* | `sec` \| `hf` \| `perf` \| `inf` |
| `-Patch` / `--patch` | `-VSau` / `--v-sau` | `1` *(khi có `Type`)* | Bắt buộc kèm `-Type` / `--type` |

```powershell
# Windows PowerShell (giữ nguyên cách gọi quen thuộc)
powershell -File scripts/build-push.ps1 -Phase 01 -Number 1 -DryRun
powershell -File scripts/build-push.ps1 -Year 27 -Month 01 -Main 1 -DryRun
powershell -File scripts/build-push.ps1 -Year 27 -Month 1 -Main 2 -Type sec -DryRun   # -> 27.01.2.sec.1
powershell -File scripts/build-push.ps1 -Year 27 -Month 01 -Main 1 -Type hf -Patch 1 -Push
```

```bash
# Linux / macOS / WSL
./scripts/build-push.sh --phase 01 --number 1 --dry-run
./scripts/build-push.sh --year 27 --month 01 --main 1 --push
./scripts/build-push.sh --year 27 --month 01 --main 1 --type hf --patch 1 --push
```

> **Đăng nhập GHCR trước khi push:** `$env:GHCR_PAT | docker login ghcr.io -u kiin11 --password-stdin` (PAT cần scope `write:packages`).

### 5.3. Triển khai & Vận hành trên Azure VM (`parish-infra-config`)

Thực hiện tại thư mục `parish-infra-config` trên máy chủ Azure:

```bash
# Deploy tag mới (tự validate regex, backup, pull, swap dotnet_app, check /health, auto-rollback nếu lỗi)
./scripts/deploy.sh 27.01.1
./scripts/deploy.sh 27.01.1.hf.1

# Rollback nhanh (< 30s) về bản DEPLOY/MIGRATE liền trước hoặc tag chỉ định
./scripts/rollback.sh
./scripts/rollback.sh 27.01.1

# Dọn dẹp image cũ theo retention policy (xem trước bằng --dry-run)
./scripts/prune-images.sh --dry-run
./scripts/prune-images.sh
```

> **An toàn dữ liệu:** Tuyệt đối **không** chạy `docker system prune --volumes` trên Production.

---

## 6. Hợp đồng Hạ tầng & Bảo mật Production (`parish-infra-config`)

- **Service Compose chuẩn:** `dotnet_app` (`container_name: parish_app`), cổng nội bộ `8080` (`ASPNETCORE_HTTP_PORTS=8080`), non-root `$APP_UID` (`1654`).
- **Endpoint Healthcheck:** `GET /health` (miễn trừ rate limit, dùng cho Docker `HEALTHCHECK`, Nginx và `deploy.sh`/`rollback.sh`).
- **Volumes & bind mounts bắt buộc:**
  - `/app/PrivateUploads` (exports, fallback, tài liệu, cache banner, tmp)
  - `/app/PrivateUploads/cloud_fallback`
  - `/app/dataprotection-keys` (bền vững Cookie & Anti-CSRF key ring)
  - `/app/logs` (Serilog rolling logs)
  - `/app/secrets:ro` (chứa `google-service-account.json` nếu dùng Service Account)
  - `/app/wwwroot/uploads/lesson_plans`
- **PostgreSQL TLS:** Bắt buộc `SSL Mode=VerifyFull` (hoặc `VerifyCA`) và `Trust Server Certificate=false` trên Production.
- **Redis:** Chạy với `--requirepass ${REDIS_PASSWORD}`, truyền `password=${REDIS_PASSWORD}` trong `ConnectionStrings__RedisConnection`, không expose cổng `6379` ra ngoài host Production.
- **Reverse Proxy & Security:** Cấu hình tường minh `AllowedHosts`, `ReverseProxy__ForwardLimit`, `ReverseProxy__KnownProxies`, `ReverseProxy__KnownNetworks` và `Security__RequireSecureCookies=true` (Production) / `false` (HTTP-only Staging).

---

## 7. Tài liệu liên quan

- Hướng dẫn Docker build & deploy chi tiết: [docs/DOCKER-BUILD-DEPLOY.md](docs/DOCKER-BUILD-DEPLOY.md)
- Kho tri thức kiến trúc, DB schema & đặc tả feature: [AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md](AI-Knowledge/AI-KNOWLEDGE-STRUCTURE.md)
- Quy tắc phát triển AI cho dự án: [gemini.md](gemini.md)
