/**
 * FEAT-EVT-POPUP (TASK-EVT-04): Quản lý hiển thị theo thứ tự cấp độ ưu tiên & cơ chế tắt thông minh (localStorage)
 * Thứ tự: CRITICAL -> HIGH -> MEDIUM -> LOW
 * - Có ContentHtml: hiển thị card đầy đủ (hero, badge, nội dung, nút Để sau, CTA).
 * - ContentHtml rỗng / null: hiển thị Banner trong suốt, không viền, full hình không bị che hay cắt ngang,
 *   click vào tấm hình là CTA, chỉ có dấu X trên cùng & nút Đóng bên dưới, Title nằm dưới cùng sau tấm hình.
 */
(function () {
    'use strict';

    function getStorageKey(popupId, version) {
        return `popup_dismissed_${popupId}_${version}`;
    }

    function getPolicyMarkerValue(policy, vnDate, isoWeek) {
        switch ((policy || 'ONCE_PER_DAY').toUpperCase()) {
            case 'ONCE_PER_WEEK':
                return isoWeek || '1';
            case 'ONCE_PER_CAMPAIGN':
                return '1';
            case 'ONCE_PER_DAY':
            default:
                return vnDate || '1';
        }
    }

    function isPopupDismissed(popup) {
        try {
            const key = getStorageKey(popup.popupId, popup.version || 1);
            const saved = window.localStorage.getItem(key);
            if (!saved) {
                return false;
            }
            const expectedMarker = getPolicyMarkerValue(
                popup.dismissPolicy,
                popup.currentVietnamDate,
                popup.currentIsoWeekKey
            );
            return saved === expectedMarker;
        } catch (err) {
            return false;
        }
    }

    function markPopupDismissed(popup) {
        try {
            const version = popup.version || 1;
            const key = getStorageKey(popup.popupId, version);
            const marker = getPolicyMarkerValue(
                popup.dismissPolicy,
                popup.currentVietnamDate,
                popup.currentIsoWeekKey
            );
            window.localStorage.setItem(key, marker);

            // Dọn các key version cũ của cùng PopupId để giữ localStorage gọn gàng
            const prefix = `popup_dismissed_${popup.popupId}_`;
            for (let i = window.localStorage.length - 1; i >= 0; i--) {
                const k = window.localStorage.key(i);
                if (k && k.startsWith(prefix) && k !== key) {
                    window.localStorage.removeItem(k);
                }
            }
        } catch (err) {
            // Bỏ qua nếu trình duyệt chặn localStorage (Incognito / Private Mode)
        }
    }

    const MAX_BANNERS_PER_OPEN = 2;

    function getPolicySortRank(policy) {
        return (policy || '').toUpperCase() === 'ONCE_PER_DAY' ? 0 : 1;
    }

    function applyPopupToModal(popup, index, total) {
        const dialogEl = document.getElementById('inAppPopupDialog');
        const fullCardWrap = document.getElementById('inAppFullCardWrap');
        const bannerOnlyWrap = document.getElementById('inAppBannerOnlyWrap');

        const tpl = document.getElementById(`inAppPopupContent_${popup.popupId}`);
        const html = tpl ? (tpl.innerHTML || '').trim() : '';
        const isBannerOnly = html.length === 0;

        if (dialogEl) {
            dialogEl.classList.toggle('is-banner-only', isBannerOnly);
        }

        if (isBannerOnly) {
            fullCardWrap?.classList.add('d-none');
            bannerOnlyWrap?.classList.remove('d-none');

            const bannerImg = document.getElementById('inAppBannerOnlyImg');
            const bannerLink = document.getElementById('inAppBannerOnlyLink');
            const bannerTitle = document.getElementById('inAppBannerOnlyTitle');
            const bannerCounter = document.getElementById('inAppBannerOnlyQueueCounter');

            if (bannerImg) {
                if (popup.resolvedBgUrl) {
                    bannerImg.src = popup.resolvedBgUrl;
                    bannerImg.alt = popup.title || 'Banner';
                    bannerImg.classList.remove('d-none');
                } else {
                    bannerImg.src = '';
                    bannerImg.classList.add('d-none');
                }
            }

            if (bannerLink) {
                if (popup.ctaUrl) {
                    bannerLink.setAttribute('href', popup.ctaUrl);
                    bannerLink.classList.remove('no-cta');
                    bannerLink.dataset.hasCta = 'true';
                } else {
                    bannerLink.setAttribute('href', 'javascript:void(0)');
                    bannerLink.classList.add('no-cta');
                    bannerLink.dataset.hasCta = 'false';
                }
            }

            if (bannerTitle) {
                bannerTitle.textContent = popup.title || '';
            }

            if (bannerCounter) {
                if (total > 1) {
                    bannerCounter.textContent = `${index + 1} / ${total}`;
                    bannerCounter.classList.remove('d-none');
                } else {
                    bannerCounter.classList.add('d-none');
                }
            }
            return;
        }

        // Chế độ Popup đầy đủ (có nội dung HTML)
        bannerOnlyWrap?.classList.add('d-none');
        fullCardWrap?.classList.remove('d-none');

        const heroEl = document.getElementById('inAppPopupHero');
        const titleEl = document.getElementById('inAppEventPopupTitle');
        const bodyEl = document.getElementById('inAppPopupContentBody');
        const seasonBadgeEl = document.getElementById('inAppPopupSeasonBadge');
        const seasonBadgeTextEl = document.getElementById('inAppPopupSeasonBadgeText');
        const queueCounterEl = document.getElementById('inAppPopupQueueCounter');
        const ctaLinkEl = document.getElementById('inAppPopupCtaLink');
        const ctaTextEl = document.getElementById('inAppPopupCtaText');

        if (heroEl) {
            if (popup.resolvedBgUrl) {
                heroEl.classList.add('has-bg-image');
                heroEl.classList.remove('no-bg-image');
                heroEl.style.backgroundImage = `url('${popup.resolvedBgUrl}')`;
            } else {
                heroEl.classList.remove('has-bg-image');
                heroEl.classList.add('no-bg-image');
                heroEl.style.backgroundImage = '';
            }
        }

        if (titleEl) {
            titleEl.textContent = popup.title || '';
        }

        if (bodyEl) {
            bodyEl.innerHTML = html;
            bodyEl.scrollTop = 0;
        }

        if (seasonBadgeEl && seasonBadgeTextEl) {
            if (popup.activeBadgeLabel) {
                seasonBadgeTextEl.textContent = popup.activeBadgeLabel;
                seasonBadgeEl.classList.remove('d-none');
            } else {
                seasonBadgeTextEl.textContent = '';
                seasonBadgeEl.classList.add('d-none');
            }
        }

        if (queueCounterEl) {
            if (total > 1) {
                queueCounterEl.textContent = `${index + 1} / ${total}`;
                queueCounterEl.classList.remove('d-none');
            } else {
                queueCounterEl.classList.add('d-none');
            }
        }

        if (ctaLinkEl && ctaTextEl) {
            if (popup.ctaText && popup.ctaUrl) {
                ctaLinkEl.setAttribute('href', popup.ctaUrl);
                ctaTextEl.textContent = popup.ctaText;
                ctaLinkEl.classList.remove('d-none');
            } else {
                ctaLinkEl.classList.add('d-none');
            }
        }
    }

    document.addEventListener('DOMContentLoaded', function () {
        const modalEl = document.getElementById('inAppEventPopupModal');
        const queueDataEl = document.getElementById('inAppPopupQueueData');
        if (!modalEl || !queueDataEl || typeof bootstrap === 'undefined' || !bootstrap.Modal) {
            return;
        }

        let rawQueue = [];
        try {
            rawQueue = JSON.parse(queueDataEl.textContent || '[]');
        } catch (err) {
            return;
        }

        if (!Array.isArray(rawQueue) || rawQueue.length === 0) {
            return;
        }

        // Sắp xếp: (1) Cấp độ ưu tiên CRITICAL -> HIGH -> MEDIUM -> LOW
        //          (2) Chính sách chỉ hiện 1 lần trong ngày (ONCE_PER_DAY) ưu tiên trước
        // Giới hạn tối đa 2 banner cho mỗi lần mở web; các banner còn lại giữ nguyên chưa đánh dấu đã xem
        // để xuất hiện ở những lần mở app/web sau.
        const sortedPending = rawQueue
            .filter(p => p && p.popupId && !isPopupDismissed(p))
            .sort((a, b) => {
                const rankDiff = (a.priorityRank || 3) - (b.priorityRank || 3);
                if (rankDiff !== 0) return rankDiff;
                return getPolicySortRank(a.dismissPolicy) - getPolicySortRank(b.dismissPolicy);
            });

        const pendingQueue = sortedPending.slice(0, MAX_BANNERS_PER_OPEN);

        if (pendingQueue.length === 0) {
            return;
        }

        let currentIndex = 0;
        let navigatingViaCta = false;
        const modalInstance = bootstrap.Modal.getOrCreateInstance(modalEl);

        const showCurrent = function () {
            if (currentIndex >= pendingQueue.length) {
                return;
            }
            navigatingViaCta = false;
            applyPopupToModal(pendingQueue[currentIndex], currentIndex, pendingQueue.length);
            modalInstance.show();
        };

        const persistCurrent = function () {
            const current = pendingQueue[currentIndex];
            if (current) {
                markPopupDismissed(current);
            }
        };

        modalEl.querySelectorAll('[data-popup-dismiss="true"]').forEach(function (btn) {
            btn.addEventListener('click', persistCurrent);
        });

        const ctaBtn = document.getElementById('inAppPopupCtaLink');
        if (ctaBtn) {
            ctaBtn.addEventListener('click', function () {
                navigatingViaCta = true;
                persistCurrent();
            });
        }

        const bannerCtaLink = document.getElementById('inAppBannerOnlyLink');
        if (bannerCtaLink) {
            bannerCtaLink.addEventListener('click', function (e) {
                if (bannerCtaLink.dataset.hasCta !== 'true') {
                    e.preventDefault();
                    return;
                }
                navigatingViaCta = true;
                persistCurrent();
            });
        }

        modalEl.addEventListener('hidden.bs.modal', function () {
            persistCurrent();
            if (navigatingViaCta) {
                return;
            }

            currentIndex += 1;
            if (currentIndex < pendingQueue.length) {
                window.setTimeout(showCurrent, 250);
            }
        });

        window.setTimeout(showCurrent, 350);
    });
})();
