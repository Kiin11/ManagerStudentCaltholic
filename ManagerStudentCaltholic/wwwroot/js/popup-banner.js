/**
 * FEAT-EVT-POPUP (TASK-EVT-04): Quản lý hiển thị & cơ chế tắt thông minh (localStorage)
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

    function isPopupDismissed(popupId, version, policy, vnDate, isoWeek) {
        try {
            const key = getStorageKey(popupId, version);
            const saved = window.localStorage.getItem(key);
            if (!saved) {
                return false;
            }
            const expectedMarker = getPolicyMarkerValue(policy, vnDate, isoWeek);
            return saved === expectedMarker;
        } catch (err) {
            return false;
        }
    }

    function markPopupDismissed(popupId, version, policy, vnDate, isoWeek) {
        try {
            const key = getStorageKey(popupId, version);
            const marker = getPolicyMarkerValue(policy, vnDate, isoWeek);
            window.localStorage.setItem(key, marker);

            // Dọn các key version cũ của cùng PopupId để giữ localStorage gọn gàng
            const prefix = `popup_dismissed_${popupId}_`;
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

    document.addEventListener('DOMContentLoaded', function () {
        const modalEl = document.getElementById('inAppEventPopupModal');
        if (!modalEl || typeof bootstrap === 'undefined' || !bootstrap.Modal) {
            return;
        }

        const popupId = modalEl.getAttribute('data-popup-id');
        const version = modalEl.getAttribute('data-popup-version') || '1';
        const policy = modalEl.getAttribute('data-dismiss-policy') || 'ONCE_PER_DAY';
        const vnDate = modalEl.getAttribute('data-vn-date') || '';
        const isoWeek = modalEl.getAttribute('data-iso-week') || '';

        if (!popupId) {
            return;
        }

        if (isPopupDismissed(popupId, version, policy, vnDate, isoWeek)) {
            return;
        }

        const persistDismiss = function () {
            markPopupDismissed(popupId, version, policy, vnDate, isoWeek);
        };

        modalEl.addEventListener('hidden.bs.modal', persistDismiss);
        modalEl.querySelectorAll('[data-popup-dismiss="true"]').forEach(function (btn) {
            btn.addEventListener('click', persistDismiss);
        });

        window.setTimeout(function () {
            const modalInstance = bootstrap.Modal.getOrCreateInstance(modalEl);
            modalInstance.show();
        }, 350);
    });
})();
