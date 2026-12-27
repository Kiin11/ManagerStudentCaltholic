#!/usr/bin/env bash
# ==============================================================================
# Kiểm tra RAM tất cả container (Nginx, Redis, App .NET) trên Linux / Azure VM
#
# Cách dùng:
#   1. Xem trực tiếp bảng RAM trên terminal:
#        ./scripts/check-containers-ram.sh
#
#   2. Xuất file JSON snapshot cho Admin System Health Dashboard (chạy cron mỗi phút):
#        * * * * * /path/to/scripts/check-containers-ram.sh --output /path/to/app/logs/container-ram-stats.json --quiet
# ==============================================================================
set -euo pipefail

OUTPUT_FILE=""
QUIET=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    -o|--output)
      OUTPUT_FILE="${2:-}"
      shift 2
      ;;
    -q|--quiet)
      QUIET=1
      shift
      ;;
    -h|--help)
      echo "Usage: $0 [--output <json-path>] [--quiet]"
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

if ! command -v docker >/dev/null 2>&1; then
  echo "Error: docker CLI not found." >&2
  exit 1
fi

to_mb() {
  local raw="$1"
  awk -v s="$raw" 'BEGIN {
    gsub(/ /, "", s);
    val = s + 0;
    if (s ~ /[Gg][Ii]?[Bb]$/)      printf "%.1f", val * 1024;
    else if (s ~ /[Mm][Ii]?[Bb]$/) printf "%.1f", val;
    else if (s ~ /[Kk][Ii]?[Bb]$/) printf "%.1f", val / 1024;
    else if (s ~ /[Bb]$/)          printf "%.1f", val / (1024 * 1024);
    else                           printf "%.1f", val;
  }'
}

classify_role() {
  local lower
  lower="$(echo "$1" | tr '[:upper:]' '[:lower:]')"
  if [[ "$lower" == *nginx* || "$lower" == *proxy* ]]; then
    echo "nginx"
  elif [[ "$lower" == *redis* ]]; then
    echo "redis"
  elif [[ "$lower" == *dotnet* || "$lower" == *parish* || "$lower" == *app* || "$lower" == *web* ]]; then
    echo "dotnet_app"
  elif [[ "$lower" == *postgres* || "$lower" == *pg* ]]; then
    echo "postgres"
  else
    echo "other"
  fi
}

# Lấy tổng RAM Host (MB) từ /proc/meminfo
HOST_TOTAL_MB="0.0"
HOST_USED_MB="0.0"
if [[ -r /proc/meminfo ]]; then
  MEM_TOTAL_KB=$(awk '/^MemTotal:/ {print $2}' /proc/meminfo)
  MEM_AVAIL_KB=$(awk '/^MemAvailable:/ {print $2}' /proc/meminfo)
  HOST_TOTAL_MB=$(awk -v t="${MEM_TOTAL_KB:-0}" 'BEGIN { printf "%.1f", t / 1024 }')
  HOST_USED_MB=$(awk -v t="${MEM_TOTAL_KB:-0}" -v a="${MEM_AVAIL_KB:-0}" 'BEGIN { printf "%.1f", (t - a) / 1024 }')
fi

CAPTURED_UTC="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
STATS_RAW="$(docker stats --no-stream --format '{{.Name}}|{{.MemUsage}}|{{.MemPerc}}|{{.CPUPerc}}' 2>/dev/null || true)"

JSON_ITEMS=""
TOTAL_CONTAINERS_MB="0.0"

if [[ "$QUIET" -eq 0 ]]; then
  printf "\n=== KIEM TRA RAM CONTAINER (NGINX / REDIS / APP .NET) - %s ===\n" "$(date '+%Y-%m-%d %H:%M:%S')"
  printf "Host RAM: %s MB / %s MB\n\n" "$HOST_USED_MB" "$HOST_TOTAL_MB"
  printf "%-28s %-12s %12s %12s %9s %9s\n" "CONTAINER" "ROLE" "RAM USED" "RAM LIMIT" "MEM %" "CPU %"
  printf "%-28s %-12s %12s %12s %9s %9s\n" "----------------------------" "------------" "------------" "------------" "---------" "---------"
fi

while IFS='|' read -r cname mem_usage mem_perc cpu_perc; do
  [[ -z "${cname:-}" ]] && continue

  role="$(classify_role "$cname")"
  used_part="$(echo "$mem_usage" | awk -F'/' '{print $1}' | tr -d ' ')"
  limit_part="$(echo "$mem_usage" | awk -F'/' '{print $2}' | tr -d ' ')"

  used_mb="$(to_mb "$used_part")"
  limit_mb="$(to_mb "$limit_part")"
  mem_pct="${mem_perc%%%}"
  cpu_pct="${cpu_perc%%%}"
  mem_pct="${mem_pct:-0}"
  cpu_pct="${cpu_pct:-0}"

  TOTAL_CONTAINERS_MB="$(awk -v a="$TOTAL_CONTAINERS_MB" -v b="$used_mb" 'BEGIN { printf "%.1f", a + b }')"

  if [[ "$QUIET" -eq 0 ]]; then
    printf "%-28s %-12s %9s MB %9s MB %8s%% %8s%%\n" "$cname" "$role" "$used_mb" "$limit_mb" "$mem_pct" "$cpu_pct"
  fi

  safe_name="$(printf '%s' "$cname" | sed 's/\\/\\\\/g; s/"/\\"/g')"
  item="{\"name\":\"${safe_name}\",\"role\":\"${role}\",\"memoryUsageMb\":${used_mb},\"memoryLimitMb\":${limit_mb},\"usagePercent\":${mem_pct},\"cpuPercent\":${cpu_pct},\"isRunning\":true,\"status\":\"Up\"}"
  if [[ -n "$JSON_ITEMS" ]]; then
    JSON_ITEMS="${JSON_ITEMS},${item}"
  else
    JSON_ITEMS="${item}"
  fi
done <<< "$STATS_RAW"

if [[ "$QUIET" -eq 0 ]]; then
  printf "%-28s %-12s %12s\n" "----------------------------" "------------" "------------"
  printf "%-28s %-12s %9s MB\n\n" "TONG RAM CONTAINERS" "" "$TOTAL_CONTAINERS_MB"
fi

if [[ -n "$OUTPUT_FILE" ]]; then
  mkdir -p "$(dirname "$OUTPUT_FILE")"
  TMP_FILE="${OUTPUT_FILE}.tmp.$$"
  printf '{"capturedAtUtc":"%s","hostTotalMemoryMb":%s,"hostUsedMemoryMb":%s,"containers":[%s]}\n' \
    "$CAPTURED_UTC" "$HOST_TOTAL_MB" "$HOST_USED_MB" "$JSON_ITEMS" > "$TMP_FILE"
  mv -f "$TMP_FILE" "$OUTPUT_FILE"
  if [[ "$QUIET" -eq 0 ]]; then
    echo "Saved snapshot JSON: $OUTPUT_FILE"
  fi
fi
