#!/usr/bin/env bash
set -euo pipefail

# ==============================================================================
# ManagerStudentCaltholic - Standardized Docker Image Build & Push Script
#
# Tag Standard (So_Quan_Ly_Docker_Image_QLGL.xlsx — "Image Build Log 2027"):
#   Main Release  : {YY}.{MM}.{v-main}                (e.g. 27.01.1)
#   Patch Release : {YY}.{MM}.{v-main}.{type}.{v-sau} (e.g. 27.01.1.hf.1)
#   {type}        : sec | hf | perf | inf (priority: sec > hf > perf > inf)
# Full Ref        : {registry}/{owner}/{name}:{tag}
# ==============================================================================

NAME="parish-app"
YEAR="$(TZ=Asia/Ho_Chi_Minh date +%y 2>/dev/null || date +%y)"
MONTH="$(TZ=Asia/Ho_Chi_Minh date +%m 2>/dev/null || date +%m)"
MAIN="1"
TYPE=""
PATCH=""
PATCH_SET=false
REGISTRY="ghcr.io"
OWNER="kiin11"
PUSH=false
DRY_RUN=false

usage() {
  cat <<EOF
Usage: $(basename "$0") [options]

Options:
  --name <name>             Image name (default: parish-app)
  --year <yy>               2-digit year (default: current Asia/Ho_Chi_Minh year)
  --month, --phase <mm>     Month 01-12; single digit 1-9 auto zero-padded (default: current month)
  --main, --number,         Main version sequence >= 1 (default: 1)
    --v-main <n>
  --type <type>             Optional patch type: sec | hf | perf | inf (priority: sec > hf > perf > inf)
  --patch, --v-sau <n>      Patch version >= 1 (defaults to 1 when --type is set)
  --registry <host>         Container registry (default: ghcr.io)
  --owner <owner>           Registry owner/namespace (default: kiin11)
  --push                    Push image to registry after build
  --dry-run                 Validate inputs and print commands without running docker
  -h, --help                Show this help message

Examples:
  ./scripts/build-push.sh --phase 01 --number 1 --dry-run
  ./scripts/build-push.sh --year 27 --month 01 --main 1 --dry-run
  ./scripts/build-push.sh --year 27 --month 01 --main 1 --type hf --patch 1 --push
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --name)                   NAME="${2:?Missing value for --name}"; shift 2 ;;
    --year)                   YEAR="${2:?Missing value for --year}"; shift 2 ;;
    --month|--phase)          MONTH="${2:?Missing value for $1}"; shift 2 ;;
    --main|--number|--v-main) MAIN="${2:?Missing value for $1}"; shift 2 ;;
    --type)                   TYPE="${2:-}"; shift 2 ;;
    --patch|--v-sau)          PATCH="${2:?Missing value for $1}"; PATCH_SET=true; shift 2 ;;
    --registry)               REGISTRY="${2:?Missing value for --registry}"; shift 2 ;;
    --owner)                  OWNER="${2:?Missing value for --owner}"; shift 2 ;;
    --push)                   PUSH=true; shift ;;
    --dry-run)                DRY_RUN=true; shift ;;
    -h|--help)                usage; exit 0 ;;
    *)
      echo "ERROR: Unknown argument: $1" >&2
      usage >&2
      exit 1
      ;;
  esac
done

# Normalize lowercase fields for OCI compatibility
NAME="$(printf '%s' "$NAME" | tr '[:upper:]' '[:lower:]')"
TYPE="$(printf '%s' "$TYPE" | tr '[:upper:]' '[:lower:]')"
REGISTRY="$(printf '%s' "$REGISTRY" | tr '[:upper:]' '[:lower:]')"
OWNER="$(printf '%s' "$OWNER" | tr '[:upper:]' '[:lower:]')"

# Zero-pad single-digit month (e.g. 1 -> 01)
if [[ "$MONTH" =~ ^[1-9]$ ]]; then
  MONTH="0${MONTH}"
fi

# Validate inputs
if [[ ! "$NAME" =~ ^[a-z0-9][a-z0-9-]*$ ]]; then
  echo "ERROR: Invalid --name '$NAME'. Expected lowercase alphanumeric and hyphens." >&2
  exit 1
fi
if [[ ! "$YEAR" =~ ^[0-9]{2}$ ]]; then
  echo "ERROR: Invalid --year '$YEAR'. Expected 2-digit year (e.g. 26, 27)." >&2
  exit 1
fi
if [[ ! "$MONTH" =~ ^(0[1-9]|1[0-2])$ ]]; then
  echo "ERROR: Invalid --month/--phase '$MONTH'. Expected month 01-12." >&2
  exit 1
fi
if [[ ! "$MAIN" =~ ^[1-9][0-9]*$ ]]; then
  echo "ERROR: Invalid --main/--number '$MAIN'. Expected positive integer >= 1." >&2
  exit 1
fi
if [[ -z "$TYPE" ]]; then
  if [[ "$PATCH_SET" == "true" ]]; then
    echo "ERROR: --patch/--v-sau requires --type (sec | hf | perf | inf)." >&2
    exit 1
  fi
else
  if [[ ! "$TYPE" =~ ^(sec|hf|perf|inf)$ ]]; then
    echo "ERROR: Invalid --type '$TYPE'. Allowed values: sec, hf, perf, inf." >&2
    exit 1
  fi
  if [[ "$PATCH_SET" == "false" || -z "$PATCH" ]]; then
    PATCH="1"
  fi
  if [[ ! "$PATCH" =~ ^[1-9][0-9]*$ ]]; then
    echo "ERROR: Invalid --patch/--v-sau '$PATCH'. Expected positive integer >= 1." >&2
    exit 1
  fi
fi
if [[ ! "$REGISTRY" =~ ^[a-z0-9.-]+(:[0-9]+)?$ ]]; then
  echo "ERROR: Invalid --registry '$REGISTRY'." >&2
  exit 1
fi
if [[ ! "$OWNER" =~ ^[a-z0-9][a-z0-9._-]*$ ]]; then
  echo "ERROR: Invalid --owner '$OWNER'." >&2
  exit 1
fi

# Generate standardized tag & validate against canonical regex
if [[ -z "$TYPE" ]]; then
  TAG="${YEAR}.${MONTH}.${MAIN}"
else
  TAG="${YEAR}.${MONTH}.${MAIN}.${TYPE}.${PATCH}"
fi

TAG_REGEX='^[0-9]{2}\.(0[1-9]|1[0-2])\.[1-9][0-9]*(\.(hf|sec|perf|inf)\.[1-9][0-9]*)?$'
if [[ ! "$TAG" =~ $TAG_REGEX ]]; then
  echo "ERROR: Generated tag '${TAG}' failed regex validation (${TAG_REGEX})." >&2
  exit 1
fi

FULL_IMAGE_REF="${REGISTRY}/${OWNER}/${NAME}:${TAG}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
DOCKERFILE_REL="ManagerStudentCaltholic/Dockerfile"

if [[ ! -f "${REPO_ROOT}/${DOCKERFILE_REL}" ]]; then
  echo "ERROR: Dockerfile not found at ${REPO_ROOT}/${DOCKERFILE_REL}" >&2
  exit 1
fi

GIT_SHA="unknown"
if command -v git >/dev/null 2>&1; then
  GIT_SHA="$(git -C "$REPO_ROOT" rev-parse --short HEAD 2>/dev/null || echo "unknown")"
fi

BUILD_CMD="docker build --platform linux/amd64 --build-arg APP_IMAGE_TAG=${TAG} -f ${DOCKERFILE_REL} -t ${FULL_IMAGE_REF} ."
PUSH_CMD="docker push ${FULL_IMAGE_REF}"
TODAY_STR="$(TZ=Asia/Ho_Chi_Minh date +%Y-%m-%d 2>/dev/null || date +%Y-%m-%d)"
SIZE_DISPLAY="TBD (dry-run)"
if [[ "$DRY_RUN" == "true" ]]; then
  STATUS_DISPLAY="DRY-RUN"
elif [[ "$PUSH" == "true" ]]; then
  STATUS_DISPLAY="BUILT+PUSHED"
else
  STATUS_DISPLAY="BUILT-LOCAL"
fi

echo "======================================================================"
echo " ManagerStudentCaltholic - Docker Image Build & Push"
echo "======================================================================"
echo " Repo Root      : ${REPO_ROOT}"
echo " Dockerfile     : ${DOCKERFILE_REL}"
echo " Git Commit     : ${GIT_SHA}"
echo " Image Tag      : ${TAG}"
echo " Full Image Ref : ${FULL_IMAGE_REF}"
echo " Push Enabled   : ${PUSH}"
echo " Dry Run        : ${DRY_RUN}"
echo "----------------------------------------------------------------------"

if [[ "$DRY_RUN" == "true" ]]; then
  echo "[DRY-RUN] Build command :"
  echo "  ${BUILD_CMD}"
  if [[ "$PUSH" == "true" ]]; then
    echo "[DRY-RUN] Push command  :"
    echo "  ${PUSH_CMD}"
  fi
else
  if ! command -v docker >/dev/null 2>&1; then
    echo "ERROR: docker CLI not found. Install Docker or trigger '.github/workflows/build-push-ghcr.yml' on GitHub Actions." >&2
    exit 1
  fi

  cd "$REPO_ROOT"
  echo "[1/3] Running: ${BUILD_CMD}"
  docker build --platform linux/amd64 --build-arg APP_IMAGE_TAG="${TAG}" -f "${DOCKERFILE_REL}" -t "${FULL_IMAGE_REF}" .

  echo "[2/3] Inspecting image size..."
  SIZE_BYTES="$(docker image inspect --format '{{.Size}}' "${FULL_IMAGE_REF}")"
  SIZE_MB="$(awk -v b="$SIZE_BYTES" 'BEGIN { printf "%.2f", b / 1048576 }')"
  SIZE_DISPLAY="${SIZE_MB} MB"

  IS_OVERSIZE="$(awk -v mb="$SIZE_MB" 'BEGIN { print (mb >= 250.0) ? "1" : "0" }')"
  if [[ "$IS_OVERSIZE" == "1" ]]; then
    echo "WARNING: Image size is ${SIZE_MB} MB (>= 250 MB target threshold)! Review Dockerfile layers and .dockerignore." >&2
  else
    echo "Image size OK: ${SIZE_MB} MB (< 250 MB target)."
  fi

  if [[ "$PUSH" == "true" ]]; then
    echo "[3/3] Pushing image: ${PUSH_CMD}"
    docker push "${FULL_IMAGE_REF}"
    echo "Push completed successfully."
  else
    echo "[3/3] Skipping push (pass --push to publish to ${REGISTRY})."
  fi
fi

echo ""
echo "--- Ready-to-paste log line (Image Build Log 2027) -------------------"
echo "${TODAY_STR} | ${NAME}:${TAG} | ${FULL_IMAGE_REF} | ${SIZE_DISPLAY} | ${GIT_SHA} | ${BUILD_CMD} | ${STATUS_DISPLAY}"
echo ""
echo "--- Azure VM Deploy Command (in parish-infra-config) ----------------"
echo "./scripts/deploy.sh ${TAG}"
echo "# Or manual compose: set APP_IMAGE_TAG=${TAG} in .env, then run:"
echo "# docker compose pull dotnet_app && docker compose up -d --no-deps dotnet_app"
echo "======================================================================"
