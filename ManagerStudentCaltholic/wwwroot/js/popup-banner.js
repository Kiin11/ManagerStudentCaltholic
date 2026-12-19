/**
 * FEAT-EVT-POPUP (TASK-EVT-04): Quản lý hiển thị theo thứ tự cấp độ ưu tiên & cơ chế tắt thông minh (localStorage)
 * Thứ tự: CRITICAL -> HIGH -> MEDIUM -> LOW
 * Key: popup_dismissed_{PopupId}_{Version}
 * Giá trị:
 *   - ONCE_PER_DAY      => yyyy-MM-dd (UTC+7 từ server)
 *   - ONCE_PER_WEEK     => yyyy-Www (Tuần ISO từ server)
 *   - ONCE_PER_CAMPAIGN => "1"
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

    function getPriorityCssClass(level) {
        switch ((level || 'MEDIUM').toUpperCase()) {
            case 'CRITICAL':
                return 'priority-critical';
            case 'HIGH':
                return 'priority-high';
            case 'LOW':
                return 'priority-low';
            case 'MEDIUM':
            default:
                return 'priority-medium';
        }
    }

    function getPriorityIconClass(level) {
        switch ((level || 'MEDIUM').toUpperCase()) {
            case 'CRITICAL':
                return 'bi-exclamation-octagon-fill';
            case 'HIGH':
                return 'bi-arrow-up-circle-fill';
            case 'LOW':
                return 'bi-info-circle-fill';
            case 'MEDIUM':
            default:
                return 'bi-bell-fill';
        }
    }

    function applyPopupToModal(popup, index, total) {
        const heroEl = document.getElementById('inAppPopupHero');
        const titleEl = document.getElementById('inAppEventPopupTitle');
        const bodyContainerEl = document.getElementById('inAppPopupBody');
        const bodyEl = document.getElementById('inAppPopupContentBody');
        const seasonBadgeEl = document.getElementById('inAppPopupSeasonBadge');
        const seasonBadgeTextEl = document.getElementById('inAppPopupSeasonBadgeText');
        const priorityBadgeEl = document.getElementById('inAppPopupPriorityBadge');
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
            const tpl = document.getElementById(`inAppPopupContent_${popup.popupId}`);
            const html = tpl ? (tpl.innerHTML || '').trim() : '';
            bodyEl.innerHTML = html;
            bodyEl.scrollTop = 0;

            const isBannerOnly = html.length === 0;
            if (bodyContainerEl) {
                bodyContainerEl.classList.toggle('d-none', isBannerOnly);
            }
            if (heroEl) {
                heroEl.classList.toggle('banner-only', isBannerOnly);
            }
        }

        if (priorityBadgeEl) {
            const level = (popup.priorityLevel || 'MEDIUM').toUpperCase();
            priorityBadgeEl.className = `inapp-popup-priority-badge ${getPriorityCssClass(level)}`;
            priorityBadgeEl.innerHTML = `<i class="bi ${getPriorityIconClass(level)} me-1"></i>${popup.priorityLabel || level}`;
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

        // Bảo đảm sắp xếp theo đúng cấp độ ưu tiên: CRITICAL (1) -> HIGH (2) -> MEDIUM (3) -> LOW (4)
        const pendingQueue = rawQueue
            .filter(p => p && p.popupId && !isPopupDismissed(p))
            .sort((a, b) => (a.priorityRank || 3) - (b.priorityRank || 3));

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
