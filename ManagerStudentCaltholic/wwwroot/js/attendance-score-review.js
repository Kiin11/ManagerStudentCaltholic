(function () {
    'use strict';

    const root = document.getElementById('asrRoot');
    if (!root) return;

    const STATUS_OPTIONS = {
        thursday_mass: [
            { value: 'PRESENT', label: 'Có đi lễ' },
            { value: 'ABSENT', label: 'Vắng lễ' }
        ],
        sunday_class: [
            { value: 'PRESENT', label: 'Có mặt' },
            { value: 'LATE', label: 'Đi trễ' },
            { value: 'ABSENT_EXCUSED', label: 'Vắng có phép' },
            { value: 'ABSENT_UNEXCUSED', label: 'Vắng không phép' }
        ],
        sunday_mass: [
            { value: 'LINED_UP', label: 'Xếp hàng' },
            { value: 'PRESENT', label: 'Có mặt' },
            { value: 'LATE', label: 'Đi trễ' },
            { value: 'ABSENT_EXCUSED', label: 'Vắng có phép' },
            { value: 'ABSENT_UNEXCUSED', label: 'Vắng không phép' }
        ]
    };

    const state = {
        academicYearId: parseInt(root.dataset.academicYearId, 10) || 0,
        classId: parseInt(root.dataset.classId, 10) || 0,
        semester: parseInt(root.dataset.semester, 10) === 2 ? 2 : 1,
        isAdmin: root.dataset.isAdmin === 'true',
        isLocked: root.dataset.isLocked === 'true',
        forceDryRun: root.dataset.forceDryrun === 'true',
        isDryRun: root.dataset.initialDryrun === 'true',
        isMobile: root.dataset.isMobile === 'true',
        canSaveRealToDb: false,
        hasAttendanceColumnInDb: false,
        attendanceColumnWeight: 1,
        isAssumedWeight: false,
        fromDate: '',
        toDate: '',
        formula: null,
        students: [],
        selectedStudentId: parseInt(new URLSearchParams(window.location.search).get('studentId') || '0', 10) || null,
        hasExplicitStudentParam: !!new URLSearchParams(window.location.search).get('studentId'),
        reviewQueue: [],
        lastCalc: null,
        searchTimer: null
    };

    const els = {
        dryRunBanner: document.getElementById('asrDryRunBanner'),
        lockedBadge: document.getElementById('asrLockedBadge'),
        classSelect: document.getElementById('asrClassSelect'),
        dryRunToggle: document.getElementById('asrDryRunToggle'),
        backLink: document.getElementById('asrBackToGradesLink'),
        alertBox: document.getElementById('asrAlertBox'),
        weightBadge: document.getElementById('asrWeightBadge'),
        noWindowWarn: document.getElementById('asrNoWindowWarn'),
        btnSem1: document.getElementById('asrBtnSem1'),
        btnSem2: document.getElementById('asrBtnSem2'),
        fromDate: document.getElementById('asrFromDate'),
        toDate: document.getElementById('asrToDate'),
        btnSaveWindow: document.getElementById('asrBtnSaveWindow'),
        baseScore: document.getElementById('asrBaseScore'),
        roundingDecimals: document.getElementById('asrRoundingDecimals'),
        btnSaveFormula: document.getElementById('asrBtnSaveFormula'),
        formulaWarnings: document.getElementById('asrFormulaWarnings'),
        criteriaContainer: document.getElementById('asrCriteriaContainer'),
        progressBadge: document.getElementById('asrProgressBadge'),
        studentSearch: document.getElementById('asrStudentSearch'),
        onlyMissingCheck: document.getElementById('asrOnlyMissingCheck'),
        studentSelect: document.getElementById('asrStudentSelect'),
        studentMetaNote: document.getElementById('asrStudentMetaNote'),
        suggestedScoreValue: document.getElementById('asrSuggestedScoreValue'),
        clampBadge: document.getElementById('asrClampBadge'),
        previewAvg: document.getElementById('asrPreviewSemesterAvg'),
        previewRank: document.getElementById('asrPreviewRank'),
        breakdownText: document.getElementById('asrBreakdownText'),
        btnSaveSingle: document.getElementById('asrBtnSaveSingle'),
        btnSaveSingleLabel: document.getElementById('asrBtnSaveSingleLabel'),
        btnToggleManual: document.getElementById('asrBtnToggleManual'),
        btnBatchCalc: document.getElementById('asrBtnBatchCalc'),
        manualPanel: document.getElementById('asrManualOverridePanel'),
        manualScoreInput: document.getElementById('asrManualScoreInput'),
        manualNoteInput: document.getElementById('asrManualNoteInput'),
        btnSaveManual: document.getElementById('asrBtnSaveManual'),
        queueCountBadge: document.getElementById('asrQueueCountBadge'),
        queueTableBody: document.getElementById('asrQueueTableBody'),
        queueMobileList: document.getElementById('asrQueueMobileList'),
        btnCommitDb: document.getElementById('asrBtnCommitDb'),
        btnCommitLabel: document.getElementById('asrBtnCommitLabel'),
        btnEndDryRun: document.getElementById('asrBtnEndDryRun'),
        adminOnlyNotice: document.getElementById('asrAdminOnlyNotice'),
        weightModalEl: document.getElementById('asrWeightPrecheckModal'),
        precheckDryRunNote: document.getElementById('asrPrecheckDryRunNote'),
        btnConfirmWeight: document.getElementById('asrBtnConfirmWeight')
    };

    let weightModal = null;

    function getCsrfToken() {
        return document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
    }

    function escapeHtml(val) {
        if (val === null || val === undefined) return '';
        return String(val)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function showAlert(message, type = 'success') {
        if (!els.alertBox) return;
        els.alertBox.className = `alert alert-${type} rounded-4 shadow-sm mb-3 py-2 px-3 small`;
        els.alertBox.textContent = message;
        els.alertBox.classList.remove('d-none');
        window.clearTimeout(els.alertBox._hideTimer);
        els.alertBox._hideTimer = window.setTimeout(() => {
            els.alertBox.classList.add('d-none');
        }, 5500);
    }

    async function apiGet(url) {
        const res = await fetch(url, { credentials: 'same-origin' });
        const json = await res.json().catch(() => ({ success: false, message: 'Phản hồi máy chủ không hợp lệ.' }));
        if (!res.ok || !json.success) {
            throw new Error(json.message || `Lỗi ${res.status}`);
        }
        return json;
    }

    async function apiPost(url, payload) {
        const res = await fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'X-CSRF-TOKEN': getCsrfToken()
            },
            body: JSON.stringify(payload)
        });
        const json = await res.json().catch(() => ({ success: false, message: 'Phản hồi máy chủ không hợp lệ.' }));
        if (!res.ok || !json.success) {
            throw new Error(json.message || `Lỗi ${res.status}`);
        }
        return json;
    }

    function roundAwayFromZero(value, decimals) {
        const factor = Math.pow(10, decimals);
        const scaled = value * factor;
        const rounded = scaled >= 0 ? Math.floor(scaled + 0.5 + 1e-12) : Math.ceil(scaled - 0.5 - 1e-12);
        return rounded / factor;
    }

    function resolveSessionCount(stats, criterionId, targetStatus) {
        if (!stats) return 0;
        const s = (targetStatus || '').toUpperCase();
        if (criterionId === 'thursday_mass') {
            return s === 'PRESENT' ? (stats.thursdayMassPresent || 0) : (stats.thursdayMassAbsent || 0);
        }
        if (criterionId === 'sunday_class') {
            if (s === 'PRESENT') return stats.sundayClassPresent || 0;
            if (s === 'LATE') return stats.sundayClassLate || 0;
            if (s === 'ABSENT_EXCUSED') return stats.sundayClassAbsentExcused || 0;
            return stats.sundayClassAbsentUnexcused || 0;
        }
        if (criterionId === 'sunday_mass') {
            if (s === 'LINED_UP') return stats.sundayMassLinedUp || 0;
            if (s === 'PRESENT') return stats.sundayMassPresent || 0;
            if (s === 'LATE') return stats.sundayMassLate || 0;
            if (s === 'ABSENT_EXCUSED') return stats.sundayMassAbsentExcused || 0;
            return stats.sundayMassAbsentUnexcused || 0;
        }
        return 0;
    }

    function evaluateCondition(count, cond) {
        const op = (cond.operator || '').toUpperCase();
        if (op === 'EQUALS') return cond.value !== null && cond.value !== undefined && count === Number(cond.value);
        if (op === 'BETWEEN') return count >= Number(cond.minValue ?? 0) && count <= Number(cond.maxValue ?? 0);
        if (op === 'GREATER_THAN') return count > Number(cond.value ?? 0);
        if (op === 'LESS_THAN') return count < Number(cond.value ?? 0);
        return false;
    }

    function calculateHybridScore(stats, formula) {
        if (!formula) {
            return { suggestedScore: 0, wasClampedToZero: false, breakdown: '', warnings: [] };
        }

        const base = Number(formula.baseScore ?? 10);
        let totalDelta = 0;
        const parts = [`Điểm gốc: ${base.toFixed(1)}`];
        const warnings = [];

        (formula.criteria || []).forEach(c => {
            if (!c.enabled) return;
            let cDelta = 0;

            (c.perSessionRules || []).forEach(r => {
                if (!r.enabled) return;
                const pts = Number(r.pointsPerSession || 0);
                if (!pts) return;
                const count = resolveSessionCount(stats, c.id, r.targetStatus);
                const sign = (r.operation || '').toUpperCase() === 'SUBTRACT' ? -1 : 1;
                cDelta += count * pts * sign;
            });

            const cg = c.conditionalRules;
            if (cg && cg.enabled && Array.isArray(cg.conditions) && cg.conditions.length > 0) {
                const count = resolveSessionCount(stats, c.id, cg.targetStatus);
                const matched = [];
                cg.conditions.forEach(cond => {
                    const op = (cond.operator || '').toUpperCase();
                    if (op === 'LESS_THAN' && Number(cond.value) >= 1) {
                        warnings.push(`Lưu ý (${c.label}): Điều kiện < ${cond.value} bao gồm cả trường hợp 0 buổi. Nếu muốn loại trừ 0 buổi, hãy dùng khoảng 1 - ${Number(cond.value) - 1}.`);
                    }
                    if (evaluateCondition(count, cond)) {
                        const sign = (cond.operation || '').toUpperCase() === 'SUBTRACT' ? -1 : 1;
                        matched.push(Number(cond.points || 0) * sign);
                    }
                });

                if (matched.length > 0) {
                    const mode = (cg.matchMode || 'BEST_SINGLE_MATCH').toUpperCase();
                    let condDelta = 0;
                    if (mode === 'FIRST_MATCH') {
                        condDelta = matched[0];
                    } else if (mode === 'SUM_ALL_MATCHED') {
                        condDelta = matched.reduce((acc, v) => acc + v, 0);
                    } else {
                        matched.sort((a, b) => {
                            const absDiff = Math.abs(b) - Math.abs(a);
                            return absDiff !== 0 ? absDiff : b - a;
                        });
                        condDelta = matched[0];
                    }
                    cDelta += condDelta;
                }
            }

            totalDelta += cDelta;
            const shortName = c.id === 'thursday_mass' ? 'Lễ T5' : c.id === 'sunday_class' ? 'Học CN' : c.id === 'sunday_mass' ? 'Lễ CN' : c.label;
            const formatted = cDelta >= 0 ? `+${Number(cDelta.toFixed(2))}` : `${Number(cDelta.toFixed(2))}`;
            parts.push(`${shortName}: ${formatted}`);
        });

        const decimals = Number(formula.roundingDecimals) === 2 ? 2 : 1;
        const raw = base + totalDelta;
        const rounded = roundAwayFromZero(raw, decimals);
        const clampedZero = rounded < 0;
        const finalScore = Math.min(10, Math.max(0, rounded));
        const clampText = clampedZero ? ' (Chặn dưới >= 0.0)' : rounded > 10 ? ' (Chặn trên <= 10.0)' : '';
        parts.push(`Gợi ý: ${finalScore.toFixed(decimals)}/10${clampText}`);

        return {
            suggestedScore: finalScore,
            wasClampedToZero: clampedZero,
            breakdown: parts.join(' | '),
            warnings: Array.from(new Set(warnings))
        };
    }

    function computePreviewAverage(student, attendanceScore) {
        if (!student || attendanceScore === null || attendanceScore === undefined || isNaN(attendanceScore)) {
            return { avg: null, rank: 'Chưa đủ điểm' };
        }
        const weight = Math.max(1, Number(state.attendanceColumnWeight || 1));
        let totalWeighted = attendanceScore * weight;
        let totalWeight = weight;

        (student.otherScores || []).forEach(os => {
            if (os.score !== null && os.score !== undefined && Number(os.weightFactor) > 0) {
                totalWeighted += Number(os.score) * Number(os.weightFactor);
                totalWeight += Number(os.weightFactor);
            }
        });

        if (totalWeight <= 0) return { avg: null, rank: 'Chưa đủ điểm' };
        const avg = roundAwayFromZero(totalWeighted / totalWeight, 2);
        const rate = Number(student.combinedAttendanceRate ?? 100);
        let rank = 'Yếu / Ở lại lớp';
        if (avg >= 9.0 && rate >= 90.0) rank = 'Xuất sắc';
        else if (avg >= 8.0 && rate >= 80.0) rank = 'Giỏi';
        else if (avg >= 6.5 && rate >= 70.0) rank = 'Khá';
        else if (avg >= 5.0 && rate >= 60.0) rank = 'Trung bình';
        return { avg, rank };
    }

    function updateModeUi() {
        if (els.dryRunBanner) {
            els.dryRunBanner.classList.toggle('d-none', !state.isDryRun);
        }
        if (els.lockedBadge) {
            els.lockedBadge.classList.toggle('d-none', !state.isLocked);
        }
        if (els.dryRunToggle) {
            els.dryRunToggle.checked = state.isDryRun;
            els.dryRunToggle.disabled = !state.canSaveRealToDb;
        }
        if (els.backLink) {
            els.backLink.href = `/Grades/Index?classId=${encodeURIComponent(state.classId)}&semester=${encodeURIComponent(state.semester)}`;
        }
        if (els.btnSem1 && els.btnSem2) {
            els.btnSem1.className = `btn btn-sm asr-touch-44 ${state.semester === 1 ? 'btn-primary' : 'btn-outline-primary'}`;
            els.btnSem2.className = `btn btn-sm asr-touch-44 ${state.semester === 2 ? 'btn-primary' : 'btn-outline-primary'}`;
        }

        const weightLabel = state.attendanceColumnWeight
            ? (state.isAssumedWeight
                ? `Cột: Chuyên cần (Hệ số ${state.attendanceColumnWeight} — Giả định Dry-run)`
                : `Cột: Chuyên cần (Hệ số ${state.attendanceColumnWeight} — Đã chọn trước khi vào)`)
            : 'Chưa thiết lập hệ số';
        if (els.weightBadge) {
            els.weightBadge.textContent = weightLabel;
        }

        if (els.btnSaveSingleLabel) {
            els.btnSaveSingleLabel.textContent = state.isDryRun
                ? 'Lưu tạm (vào Redis Dry-run)'
                : 'Lưu điểm (Đưa vào Bước 5)';
        }

        const count = state.reviewQueue.length;
        if (els.queueCountBadge) {
            els.queueCountBadge.textContent = `${count} học sinh`;
        }

        // Bước 5 CTA buttons theo vai trò & chế độ
        const canCommit = state.canSaveRealToDb && !state.isAdmin && !state.isLocked;
        if (els.btnCommitDb) {
            els.btnCommitDb.classList.toggle('d-none', !canCommit);
            els.btnCommitDb.disabled = count === 0;
        }
        if (els.btnCommitLabel) {
            els.btnCommitLabel.textContent = state.isDryRun
                ? `Chốt & Lưu thật vào Sổ điểm (${count} học sinh)`
                : `Lưu vào Sổ điểm (${count} học sinh)`;
        }
        if (els.btnEndDryRun) {
            els.btnEndDryRun.classList.toggle('d-none', !state.isDryRun);
        }
        if (els.adminOnlyNotice) {
            els.adminOnlyNotice.classList.toggle('d-none', canCommit);
        }
    }

    function renderCriteriaEditor() {
        if (!els.criteriaContainer || !state.formula) return;
        const criteria = state.formula.criteria || [];

        if (els.baseScore) els.baseScore.value = Number(state.formula.baseScore ?? 10).toFixed(1);
        if (els.roundingDecimals) els.roundingDecimals.value = String(state.formula.roundingDecimals === 2 ? 2 : 1);

        let html = '';
        criteria.forEach((c, cIdx) => {
            const opts = STATUS_OPTIONS[c.id] || STATUS_OPTIONS.sunday_class;
            const psHtml = (c.perSessionRules || []).map((r, rIdx) => {
                const statusSelect = opts.map(o => `<option value="${o.value}" ${r.targetStatus === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('');
                return `
                    <div class="d-flex flex-wrap align-items-center gap-1 mb-1">
                        <input type="checkbox" class="form-check-input asr-ps-enabled" data-c="${cIdx}" data-r="${rIdx}" ${r.enabled ? 'checked' : ''} />
                        <select class="form-select form-select-sm flex-grow-1 asr-ps-status" data-c="${cIdx}" data-r="${rIdx}" style="min-width: 115px;">${statusSelect}</select>
                        <select class="form-select form-select-sm asr-ps-op" data-c="${cIdx}" data-r="${rIdx}" style="width: 68px;">
                            <option value="ADD" ${r.operation === 'ADD' ? 'selected' : ''}>Cộng</option>
                            <option value="SUBTRACT" ${r.operation === 'SUBTRACT' ? 'selected' : ''}>Trừ</option>
                        </select>
                        <input type="number" class="form-control form-control-sm asr-ps-pts" data-c="${cIdx}" data-r="${rIdx}" min="0" max="10" step="0.05" value="${Number(r.pointsPerSession || 0)}" style="width: 72px;" />
                        <button type="button" class="btn btn-sm btn-outline-danger py-0 px-1 asr-ps-del" data-c="${cIdx}" data-r="${rIdx}" title="Xóa dòng">&times;</button>
                    </div>`;
            }).join('');

            const cg = c.conditionalRules || { enabled: false, targetStatus: opts[0].value, matchMode: 'BEST_SINGLE_MATCH', conditions: [] };
            const condStatusSelect = opts.map(o => `<option value="${o.value}" ${cg.targetStatus === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('');
            const condsHtml = (cg.conditions || []).map((cond, idx) => {
                const op = (cond.operator || 'EQUALS').toUpperCase();
                const isBetween = op === 'BETWEEN';
                return `
                    <div class="d-flex flex-wrap align-items-center gap-1 mb-1">
                        <select class="form-select form-select-sm asr-cond-op" data-c="${cIdx}" data-k="${idx}" style="width: 98px;">
                            <option value="EQUALS" ${op === 'EQUALS' ? 'selected' : ''}>Bằng (=)</option>
                            <option value="BETWEEN" ${op === 'BETWEEN' ? 'selected' : ''}>Khoảng</option>
                            <option value="GREATER_THAN" ${op === 'GREATER_THAN' ? 'selected' : ''}>Lớn (&gt;)</option>
                            <option value="LESS_THAN" ${op === 'LESS_THAN' ? 'selected' : ''}>Nhỏ (&lt;)</option>
                        </select>
                        ${isBetween
                            ? `<input type="number" class="form-control form-control-sm asr-cond-min" data-c="${cIdx}" data-k="${idx}" min="0" value="${cond.minValue ?? 1}" style="width: 56px;" placeholder="Từ" />
                               <span class="small">-</span>
                               <input type="number" class="form-control form-control-sm asr-cond-max" data-c="${cIdx}" data-k="${idx}" min="0" value="${cond.maxValue ?? 3}" style="width: 56px;" placeholder="Đến" />`
                            : `<input type="number" class="form-control form-control-sm asr-cond-val" data-c="${cIdx}" data-k="${idx}" min="0" value="${cond.value ?? 0}" style="width: 64px;" />`
                        }
                        <select class="form-select form-select-sm asr-cond-sign" data-c="${cIdx}" data-k="${idx}" style="width: 62px;">
                            <option value="ADD" ${cond.operation === 'ADD' ? 'selected' : ''}>+</option>
                            <option value="SUBTRACT" ${cond.operation === 'SUBTRACT' ? 'selected' : ''}>-</option>
                        </select>
                        <input type="number" class="form-control form-control-sm asr-cond-pts" data-c="${cIdx}" data-k="${idx}" min="0" max="10" step="0.05" value="${Number(cond.points || 0)}" style="width: 66px;" />
                        <button type="button" class="btn btn-sm btn-outline-danger py-0 px-1 asr-cond-del" data-c="${cIdx}" data-k="${idx}" title="Xóa">&times;</button>
                    </div>`;
            }).join('');

            const bodyInner = `
                <div class="mb-2">
                    <div class="d-flex justify-content-between align-items-center mb-1">
                        <span class="small fw-semibold text-secondary">A. Theo từng buổi</span>
                        <button type="button" class="btn btn-link btn-sm p-0 text-decoration-none asr-ps-add" data-c="${cIdx}">+ Thêm dòng</button>
                    </div>
                    ${psHtml || '<div class="small text-muted fst-italic">Chưa có quy tắc theo buổi</div>'}
                </div>
                <div class="border-top pt-2">
                    <div class="d-flex justify-content-between align-items-center mb-1">
                        <label class="form-check-label small fw-semibold text-secondary">
                            <input type="checkbox" class="form-check-input me-1 asr-cg-enabled" data-c="${cIdx}" ${cg.enabled ? 'checked' : ''} />
                            B. Điều kiện số buổi
                        </label>
                        <button type="button" class="btn btn-link btn-sm p-0 text-decoration-none asr-cond-add" data-c="${cIdx}">+ Thêm điều kiện</button>
                    </div>
                    <div class="${cg.enabled ? '' : 'opacity-50'}">
                        <div class="d-flex gap-1 mb-1">
                            <select class="form-select form-select-sm asr-cg-status" data-c="${cIdx}">${condStatusSelect}</select>
                            <select class="form-select form-select-sm asr-cg-mode" data-c="${cIdx}">
                                <option value="BEST_SINGLE_MATCH" ${cg.matchMode === 'BEST_SINGLE_MATCH' ? 'selected' : ''}>1 mức cao nhất</option>
                                <option value="FIRST_MATCH" ${cg.matchMode === 'FIRST_MATCH' ? 'selected' : ''}>Khớp đầu tiên</option>
                                <option value="SUM_ALL_MATCHED" ${cg.matchMode === 'SUM_ALL_MATCHED' ? 'selected' : ''}>Cộng dồn tất cả</option>
                            </select>
                        </div>
                        ${condsHtml || '<div class="small text-muted fst-italic">Chưa có điều kiện so sánh</div>'}
                    </div>
                </div>`;

            if (state.isMobile) {
                html += `
                    <div class="accordion-item rounded-3 mb-2 border overflow-hidden">
                        <h2 class="accordion-header">
                            <button class="accordion-button ${cIdx === 0 ? '' : 'collapsed'} py-2 px-3 small fw-bold" type="button" data-bs-toggle="collapse" data-bs-target="#asrCritCol${cIdx}">
                                <input type="checkbox" class="form-check-input me-2 asr-crit-enabled" data-c="${cIdx}" ${c.enabled ? 'checked' : ''} onclick="event.stopPropagation()" />
                                ${escapeHtml(c.label)}
                            </button>
                        </h2>
                        <div id="asrCritCol${cIdx}" class="accordion-collapse collapse ${cIdx === 0 ? 'show' : ''}">
                            <div class="accordion-body p-2">${bodyInner}</div>
                        </div>
                    </div>`;
            } else {
                html += `
                    <div class="col-lg-4 col-md-12">
                        <div class="asr-criterion-box h-100">
                            <div class="d-flex align-items-center justify-content-between mb-2 pb-1 border-bottom">
                                <label class="form-check-label fw-bold text-dark">
                                    <input type="checkbox" class="form-check-input me-1 asr-crit-enabled" data-c="${cIdx}" ${c.enabled ? 'checked' : ''} />
                                    ${escapeHtml(c.label)}
                                </label>
                            </div>
                            ${bodyInner}
                        </div>
                    </div>`;
            }
        });

        els.criteriaContainer.innerHTML = html;
        recalculateCurrentStudent();
    }

    function bindFormulaEditorEvents() {
        if (!els.criteriaContainer) return;

        els.criteriaContainer.addEventListener('change', (e) => {
            const t = e.target;
            const cIdx = Number(t.dataset.c);
            const crit = state.formula?.criteria?.[cIdx];
            if (!crit) return;

            if (t.classList.contains('asr-crit-enabled')) {
                crit.enabled = t.checked;
            } else if (t.classList.contains('asr-ps-enabled')) {
                crit.perSessionRules[Number(t.dataset.r)].enabled = t.checked;
            } else if (t.classList.contains('asr-ps-status')) {
                crit.perSessionRules[Number(t.dataset.r)].targetStatus = t.value;
            } else if (t.classList.contains('asr-ps-op')) {
                crit.perSessionRules[Number(t.dataset.r)].operation = t.value;
            } else if (t.classList.contains('asr-ps-pts')) {
                crit.perSessionRules[Number(t.dataset.r)].pointsPerSession = Math.max(0, Number(t.value || 0));
            } else if (t.classList.contains('asr-cg-enabled')) {
                crit.conditionalRules.enabled = t.checked;
                renderCriteriaEditor();
                return;
            } else if (t.classList.contains('asr-cg-status')) {
                crit.conditionalRules.targetStatus = t.value;
            } else if (t.classList.contains('asr-cg-mode')) {
                crit.conditionalRules.matchMode = t.value;
            } else if (t.classList.contains('asr-cond-op')) {
                const cond = crit.conditionalRules.conditions[Number(t.dataset.k)];
                cond.operator = t.value;
                if (t.value === 'BETWEEN') {
                    cond.minValue = cond.minValue ?? 1;
                    cond.maxValue = cond.maxValue ?? 3;
                } else {
                    cond.value = cond.value ?? (t.value === 'LESS_THAN' ? 2 : 0);
                }
                renderCriteriaEditor();
                return;
            } else if (t.classList.contains('asr-cond-val')) {
                crit.conditionalRules.conditions[Number(t.dataset.k)].value = Math.max(0, parseInt(t.value || '0', 10));
            } else if (t.classList.contains('asr-cond-min')) {
                crit.conditionalRules.conditions[Number(t.dataset.k)].minValue = Math.max(0, parseInt(t.value || '0', 10));
            } else if (t.classList.contains('asr-cond-max')) {
                crit.conditionalRules.conditions[Number(t.dataset.k)].maxValue = Math.max(0, parseInt(t.value || '0', 10));
            } else if (t.classList.contains('asr-cond-sign')) {
                crit.conditionalRules.conditions[Number(t.dataset.k)].operation = t.value;
            } else if (t.classList.contains('asr-cond-pts')) {
                crit.conditionalRules.conditions[Number(t.dataset.k)].points = Math.max(0, Number(t.value || 0));
            }

            recalculateCurrentStudent();
        });

        els.criteriaContainer.addEventListener('click', (e) => {
            const btn = e.target.closest('button');
            if (!btn) return;
            const cIdx = Number(btn.dataset.c);
            const crit = state.formula?.criteria?.[cIdx];
            if (!crit) return;

            if (btn.classList.contains('asr-ps-add')) {
                const defaultStatus = (STATUS_OPTIONS[crit.id] || STATUS_OPTIONS.sunday_class)[0].value;
                crit.perSessionRules.push({ enabled: true, targetStatus: defaultStatus, operation: 'ADD', pointsPerSession: 0.1 });
                renderCriteriaEditor();
            } else if (btn.classList.contains('asr-ps-del')) {
                crit.perSessionRules.splice(Number(btn.dataset.r), 1);
                renderCriteriaEditor();
            } else if (btn.classList.contains('asr-cond-add')) {
                crit.conditionalRules.enabled = true;
                crit.conditionalRules.conditions.push({ operator: 'BETWEEN', minValue: 1, maxValue: 3, operation: 'ADD', points: 0.5 });
                renderCriteriaEditor();
            } else if (btn.classList.contains('asr-cond-del')) {
                crit.conditionalRules.conditions.splice(Number(btn.dataset.k), 1);
                renderCriteriaEditor();
            }
        });
    }

    function renderDonutSvg(present, absent) {
        const container = document.getElementById('asrThuDonut');
        if (!container) return;
        const total = present + absent;
        const pct = total > 0 ? Math.round((present / total) * 100) : 0;
        const r = 22;
        const c = 2 * Math.PI * r;
        const dash = (pct / 100) * c;
        container.innerHTML = `
            <svg viewBox="0 0 56 56" width="56" height="56">
                <circle cx="28" cy="28" r="${r}" fill="none" stroke="#e2e8f0" stroke-width="7"></circle>
                <circle cx="28" cy="28" r="${r}" fill="none" stroke="#0f3562" stroke-width="7"
                        stroke-dasharray="${dash.toFixed(1)} ${c.toFixed(1)}" transform="rotate(-90 28 28)"></circle>
                <text x="28" y="32" text-anchor="middle" font-size="11" font-weight="700" fill="#0f3562">${pct}%</text>
            </svg>`;
    }

    function getSelectedStudent() {
        return state.students.find(s => Number(s.studentId) === Number(state.selectedStudentId)) || null;
    }

    function renderSelectedStudentStats() {
        const st = getSelectedStudent();
        if (!st) {
            if (els.studentMetaNote) els.studentMetaNote.textContent = 'Không có thiếu nhi nào phù hợp bộ lọc.';
            if (els.suggestedScoreValue) els.suggestedScoreValue.textContent = '--';
            if (els.previewAvg) els.previewAvg.textContent = '--';
            if (els.previewRank) els.previewRank.textContent = '--';
            if (els.breakdownText) els.breakdownText.textContent = 'Hãy chọn hoặc bỏ lọc để xem thiếu nhi.';
            if (els.btnSaveSingle) els.btnSaveSingle.disabled = true;
            return;
        }

        if (els.btnSaveSingle) els.btnSaveSingle.disabled = false;
        const s = st.stats || {};

        if (els.studentMetaNote) {
            const dbNote = st.hasExistingDbScore
                ? `Đã có điểm trong Sổ điểm: ${Number(st.existingDbAttendanceScore).toFixed(1)}`
                : 'Chưa có điểm chuyên cần trong Sổ điểm';
            els.studentMetaNote.textContent = `Mã: ${st.studentCode} • ${dbNote}`;
        }

        if (state.isMobile) {
            const t = document.getElementById('asrMobStatThu');
            const cl = document.getElementById('asrMobStatClass');
            const sm = document.getElementById('asrMobStatSunMass');
            if (t) t.textContent = `${s.thursdayMassPresent || 0} Có / ${s.thursdayMassAbsent || 0} Không`;
            if (cl) cl.textContent = `${s.sundayClassPresent || 0} Có - ${s.sundayClassLate || 0} Trễ - ${s.sundayClassAbsentExcused || 0} VCP - ${s.sundayClassAbsentUnexcused || 0} VKP`;
            if (sm) sm.textContent = `${s.sundayMassLinedUp || 0} Xếp hàng - ${s.sundayMassPresent || 0} Có - ${s.sundayMassLate || 0} Trễ - ${s.sundayMassAbsentExcused || 0} VCP - ${s.sundayMassAbsentUnexcused || 0} VKP`;
        } else {
            const setTxt = (id, v) => { const el = document.getElementById(id); if (el) el.textContent = String(v || 0); };
            setTxt('asrStatThuPresent', s.thursdayMassPresent);
            setTxt('asrStatThuAbsent', s.thursdayMassAbsent);
            setTxt('asrStatClassPresent', s.sundayClassPresent);
            setTxt('asrStatClassLate', s.sundayClassLate);
            setTxt('asrStatClassExcused', s.sundayClassAbsentExcused);
            setTxt('asrStatClassUnexcused', s.sundayClassAbsentUnexcused);
            setTxt('asrStatSunLinedUp', s.sundayMassLinedUp);
            setTxt('asrStatSunPresent', s.sundayMassPresent);
            setTxt('asrStatSunLate', s.sundayMassLate);
            setTxt('asrStatSunExcused', s.sundayMassAbsentExcused);
            setTxt('asrStatSunUnexcused', s.sundayMassAbsentUnexcused);
            renderDonutSvg(s.thursdayMassPresent || 0, s.thursdayMassAbsent || 0);
        }

        recalculateCurrentStudent();
    }

    function recalculateCurrentStudent() {
        const st = getSelectedStudent();
        const calc = calculateHybridScore(st?.stats || {}, state.formula);
        state.lastCalc = calc;

        if (els.formulaWarnings) {
            if (calc.warnings.length > 0) {
                els.formulaWarnings.innerHTML = calc.warnings.map(w => `<div><i class="bi bi-exclamation-triangle-fill me-1"></i>${escapeHtml(w)}</div>`).join('');
                els.formulaWarnings.classList.remove('d-none');
            } else {
                els.formulaWarnings.classList.add('d-none');
            }
        }

        if (!st) return;

        const decimals = Number(state.formula?.roundingDecimals) === 2 ? 2 : 1;
        if (els.suggestedScoreValue) {
            els.suggestedScoreValue.textContent = calc.suggestedScore.toFixed(decimals);
        }
        if (els.clampBadge) {
            els.clampBadge.classList.toggle('d-none', !calc.wasClampedToZero);
        }
        if (els.breakdownText) {
            els.breakdownText.textContent = calc.breakdown;
        }
        if (els.manualScoreInput && els.manualPanel?.classList.contains('d-none')) {
            els.manualScoreInput.value = calc.suggestedScore.toFixed(decimals);
        }

        const preview = computePreviewAverage(st, calc.suggestedScore);
        if (els.previewAvg) {
            els.previewAvg.textContent = preview.avg !== null ? preview.avg.toFixed(2) : '---';
        }
        if (els.previewRank) {
            els.previewRank.textContent = preview.rank;
        }
    }

    function renderReviewQueue() {
        updateModeUi();
        const queue = state.reviewQueue || [];

        if (state.isMobile && els.queueMobileList) {
            if (queue.length === 0) {
                els.queueMobileList.innerHTML = '<div class="text-center text-muted small py-3">Chưa có học sinh nào trong danh sách Bước 5.</div>';
                return;
            }

            els.queueMobileList.innerHTML = queue.map((item, idx) => {
                const badge = item.isManualOverride
                    ? `<span class="badge bg-info-subtle text-info-emphasis">Sửa tay</span>`
                    : state.isDryRun
                        ? `<span class="badge bg-warning-subtle text-warning-emphasis">Dry-run 12h</span>`
                        : `<span class="badge bg-success-subtle text-success-emphasis">Tự động</span>`;
                return `
                    <div class="border rounded-3 p-2 bg-light">
                        <div class="d-flex justify-content-between align-items-start gap-2">
                            <div>
                                <div class="fw-bold small">${idx + 1}. ${escapeHtml(item.fullName)}</div>
                                <div class="text-muted" style="font-size: 0.78rem;">${escapeHtml(item.studentCode)} • ${badge}</div>
                                ${item.manualNote ? `<div class="text-secondary fst-italic" style="font-size: 0.75rem;">Lý do: ${escapeHtml(item.manualNote)}</div>` : ''}
                            </div>
                            <div class="text-end">
                                <div class="fw-bold text-primary">${Number(item.finalDryRunScore).toFixed(1)} đ</div>
                                <div class="text-muted" style="font-size: 0.75rem;">ĐTB: ${item.tempSemesterAverage !== null && item.tempSemesterAverage !== undefined ? Number(item.tempSemesterAverage).toFixed(2) : '---'}</div>
                            </div>
                        </div>
                        <div class="d-flex justify-content-end gap-2 mt-2">
                            <button type="button" class="btn btn-sm btn-outline-primary py-1 px-2 asr-q-edit" data-sid="${item.studentId}">Sửa lại</button>
                            <button type="button" class="btn btn-sm btn-outline-danger py-1 px-2 asr-q-remove" data-sid="${item.studentId}">Xóa</button>
                        </div>
                    </div>`;
            }).join('');
            return;
        }

        if (!els.queueTableBody) return;
        if (queue.length === 0) {
            els.queueTableBody.innerHTML = '<tr><td colspan="7" class="text-center text-muted py-4">Chưa có học sinh nào trong danh sách Bước 5.</td></tr>';
            return;
        }

        els.queueTableBody.innerHTML = queue.map((item, idx) => {
            const tag = item.isManualOverride
                ? `<span class="badge bg-info-subtle text-info-emphasis ms-1" title="${escapeHtml(item.manualNote || '')}">Sửa tay</span>`
                : state.isDryRun
                    ? `<span class="badge bg-warning-subtle text-warning-emphasis ms-1">Redis Dry-run 12h</span>`
                    : `<span class="badge bg-success-subtle text-success-emphasis ms-1">Tự động</span>`;
            const noteLine = item.manualNote ? `<div class="text-muted fst-italic" style="font-size: 0.75rem;">${escapeHtml(item.manualNote)}</div>` : '';
            return `
                <tr>
                    <td class="text-center">${idx + 1}</td>
                    <td class="text-center fw-semibold text-primary">${escapeHtml(item.studentCode)}</td>
                    <td>${escapeHtml(item.fullName)}${noteLine}</td>
                    <td class="text-center fw-bold">${Number(item.finalDryRunScore).toFixed(1)}${tag}</td>
                    <td class="text-center fw-semibold text-primary">${item.tempSemesterAverage !== null && item.tempSemesterAverage !== undefined ? Number(item.tempSemesterAverage).toFixed(2) : '---'}</td>
                    <td class="text-center">${escapeHtml(item.tempRank || '---')}</td>
                    <td class="text-center">
                        <button type="button" class="btn btn-sm btn-outline-primary py-0 px-2 me-1 asr-q-edit" data-sid="${item.studentId}">Sửa lại</button>
                        <button type="button" class="btn btn-sm btn-outline-danger py-0 px-2 asr-q-remove" data-sid="${item.studentId}">Xóa</button>
                    </td>
                </tr>`;
        }).join('');
    }

    async function loadStudents() {
        if (!state.fromDate || !state.toDate) return;
        const onlyMissing = els.onlyMissingCheck ? els.onlyMissingCheck.checked : true;
        const term = els.studentSearch ? els.studentSearch.value.trim() : '';

        const qs = new URLSearchParams({
            classId: String(state.classId),
            semester: String(state.semester),
            fromDate: state.fromDate,
            toDate: state.toDate,
            searchTerm: term,
            onlyMissing: String(onlyMissing),
            isDryRun: String(state.isDryRun)
        });

        try {
            const res = await apiGet(`/Grades/GetAttendanceReviewStudents?${qs.toString()}`);
            const data = res.data;
            state.students = data.students || [];

            if (els.progressBadge) {
                els.progressBadge.textContent = `Còn ${data.missingAttendanceCount}/${data.totalClassStudents} em chưa có điểm chuyên cần (Bước 5: ${data.inQueueCount})`;
            }

            if (els.studentSelect) {
                if (state.students.length === 0) {
                    els.studentSelect.innerHTML = '<option value="">-- Không còn học sinh nào theo bộ lọc --</option>';
                    state.selectedStudentId = null;
                } else {
                    const keepCurrent = state.students.some(s => Number(s.studentId) === Number(state.selectedStudentId));
                    if (!keepCurrent) {
                        state.selectedStudentId = state.students[0].studentId;
                    }
                    els.studentSelect.innerHTML = state.students.map(s => {
                        const sel = Number(s.studentId) === Number(state.selectedStudentId) ? 'selected' : '';
                        const suffix = s.hasExistingDbScore ? ` [ĐÃ LƯU: ${Number(s.existingDbAttendanceScore).toFixed(1)}]` : s.isInReviewQueue ? ' [ĐANG Ở BƯỚC 5]' : '';
                        return `<option value="${s.studentId}" ${sel}>${escapeHtml(s.displayName)} (${escapeHtml(s.studentCode)})${suffix}</option>`;
                    }).join('');
                }
            }

            renderSelectedStudentStats();
        } catch (err) {
            showAlert(err.message, 'danger');
        }
    }

    async function loadInitialState(requestedDryRun = null) {
        const qs = new URLSearchParams({
            classId: String(state.classId),
            semester: String(state.semester)
        });
        if (requestedDryRun !== null) {
            qs.set('dryRun', String(requestedDryRun));
        }

        try {
            const res = await apiGet(`/Grades/GetAttendanceReviewInit?${qs.toString()}`);
            const d = res.data;

            state.academicYearId = d.academicYearId;
            state.isAdmin = d.isAdmin;
            state.isLocked = d.isGradeLocked;
            state.canSaveRealToDb = d.canSaveRealToDb;
            state.isDryRun = d.isDryRun;
            state.hasAttendanceColumnInDb = d.hasAttendanceColumnInDb;
            state.attendanceColumnWeight = d.attendanceColumnWeight || 1;
            state.isAssumedWeight = d.isAssumedWeight;
            state.fromDate = d.fromDate;
            state.toDate = d.toDate;
            state.formula = d.formula;
            state.reviewQueue = d.reviewQueue || [];

            if (els.fromDate) els.fromDate.value = state.fromDate;
            if (els.toDate) els.toDate.value = state.toDate;
            if (els.noWindowWarn) els.noWindowWarn.classList.toggle('d-none', !!d.hasSavedTimeWindow);

            updateModeUi();
            renderCriteriaEditor();
            renderReviewQueue();

            // Pre-check Hệ số (Patch #2): Chỉ bật Modal nếu chưa có cột Chuyên cần (và chưa chọn hệ số giả định)
            if (d.requiresWeightSetup && els.weightModalEl) {
                if (els.precheckDryRunNote) {
                    els.precheckDryRunNote.classList.toggle('d-none', !state.isDryRun);
                }
                weightModal = bootstrap.Modal.getOrCreateInstance(els.weightModalEl);
                weightModal.show();
            } else if (weightModal) {
                weightModal.hide();
            }

            if (state.hasExplicitStudentParam && els.onlyMissingCheck) {
                els.onlyMissingCheck.checked = false;
                state.hasExplicitStudentParam = false;
            }
            await loadStudents();
        } catch (err) {
            showAlert(err.message, 'danger');
        }
    }

    async function saveCurrentStudentToQueue(isManual) {
        const st = getSelectedStudent();
        if (!st || !state.lastCalc) {
            showAlert('Vui lòng chọn học sinh trước khi lưu.', 'warning');
            return;
        }

        let finalScore = state.lastCalc.suggestedScore;
        let manualNote = null;

        if (isManual) {
            finalScore = Number(els.manualScoreInput?.value);
            manualNote = (els.manualNoteInput?.value || '').trim();
            if (isNaN(finalScore) || finalScore < 0 || finalScore > 10) {
                showAlert('Điểm điều chỉnh tay bắt buộc nằm trong khoảng [0.0, 10.0].', 'danger');
                return;
            }
            if (!manualNote) {
                showAlert('Vui lòng nhập ghi chú lý do ngoại lệ khi điều chỉnh tay.', 'warning');
                return;
            }
        }

        try {
            const res = await apiPost('/Grades/SaveAttendanceReviewItemToRedis', {
                classId: state.classId,
                semester: state.semester,
                studentId: st.studentId,
                enrollmentId: st.enrollmentId,
                isDryRun: state.isDryRun,
                suggestedScore: state.lastCalc.suggestedScore,
                finalScore: finalScore,
                isManualOverride: isManual,
                manualNote: manualNote,
                breakdown: state.lastCalc.breakdown,
                attendanceColumnWeight: state.attendanceColumnWeight || 1,
                isAssumedWeight: state.isAssumedWeight
            });

            const saved = res.data;
            const idx = state.reviewQueue.findIndex(x => Number(x.studentId) === Number(saved.studentId));
            if (idx >= 0) state.reviewQueue[idx] = saved;
            else state.reviewQueue.push(saved);

            if (els.manualPanel) els.manualPanel.classList.add('d-none');
            if (els.manualNoteInput) els.manualNoteInput.value = '';

            renderReviewQueue();
            showAlert(res.message, 'success');
            await loadStudents();
        } catch (err) {
            showAlert(err.message, 'danger');
        }
    }

    function bindEvents() {
        bindFormulaEditorEvents();

        els.classSelect?.addEventListener('change', () => {
            state.classId = parseInt(els.classSelect.value, 10);
            state.selectedStudentId = null;
            loadInitialState(state.isDryRun);
        });

        [els.btnSem1, els.btnSem2].forEach(btn => {
            btn?.addEventListener('click', () => {
                state.semester = parseInt(btn.dataset.semester, 10);
                state.selectedStudentId = null;
                loadInitialState(state.isDryRun);
            });
        });

        els.dryRunToggle?.addEventListener('change', () => {
            state.isDryRun = els.dryRunToggle.checked;
            loadInitialState(state.isDryRun);
        });

        els.btnConfirmWeight?.addEventListener('click', async () => {
            const chosen = document.querySelector('input[name="asrPrecheckWeight"]:checked')?.value || '1';
            try {
                const res = await apiPost('/Grades/EnsureAttendanceScoreColumn', {
                    classId: state.classId,
                    semester: state.semester,
                    weightFactor: parseInt(chosen, 10),
                    isDryRun: state.isDryRun
                });
                state.attendanceColumnWeight = res.data.weightFactor;
                state.isAssumedWeight = res.data.isAssumedWeight;
                state.hasAttendanceColumnInDb = !res.data.isAssumedWeight;
                if (weightModal) weightModal.hide();
                updateModeUi();
                showAlert(res.message, 'success');
                recalculateCurrentStudent();
            } catch (err) {
                showAlert(err.message, 'danger');
            }
        });

        const saveConfigHandler = async () => {
            state.fromDate = els.fromDate?.value || state.fromDate;
            state.toDate = els.toDate?.value || state.toDate;
            if (!state.fromDate || !state.toDate) {
                showAlert('Vui lòng chọn đủ Từ ngày và Đến ngày.', 'warning');
                return;
            }
            try {
                const res = await apiPost('/Grades/SaveAttendanceGradingConfig', {
                    classId: state.classId,
                    semester: state.semester,
                    fromDate: state.fromDate,
                    toDate: state.toDate,
                    formula: state.formula,
                    isDryRun: state.isDryRun
                });
                if (els.noWindowWarn) els.noWindowWarn.classList.add('d-none');
                showAlert(res.message, 'success');
                await loadStudents();
            } catch (err) {
                showAlert(err.message, 'danger');
            }
        };

        els.btnSaveWindow?.addEventListener('click', saveConfigHandler);
        els.btnSaveFormula?.addEventListener('click', saveConfigHandler);

        els.fromDate?.addEventListener('change', () => { state.fromDate = els.fromDate.value; loadStudents(); });
        els.toDate?.addEventListener('change', () => { state.toDate = els.toDate.value; loadStudents(); });

        els.baseScore?.addEventListener('input', () => {
            if (!state.formula) return;
            state.formula.baseScore = Math.min(10, Math.max(0, Number(els.baseScore.value || 0)));
            recalculateCurrentStudent();
        });

        els.roundingDecimals?.addEventListener('change', () => {
            if (!state.formula) return;
            state.formula.roundingDecimals = parseInt(els.roundingDecimals.value, 10) === 2 ? 2 : 1;
            recalculateCurrentStudent();
        });

        els.studentSearch?.addEventListener('input', () => {
            window.clearTimeout(state.searchTimer);
            state.searchTimer = window.setTimeout(() => loadStudents(), 260);
        });

        els.onlyMissingCheck?.addEventListener('change', () => loadStudents());

        els.studentSelect?.addEventListener('change', () => {
            state.selectedStudentId = parseInt(els.studentSelect.value, 10) || null;
            renderSelectedStudentStats();
        });

        els.btnSaveSingle?.addEventListener('click', () => saveCurrentStudentToQueue(false));
        els.btnToggleManual?.addEventListener('click', () => {
            if (!els.manualPanel) return;
            els.manualPanel.classList.toggle('d-none');
            if (!els.manualPanel.classList.contains('d-none') && state.lastCalc && els.manualScoreInput) {
                els.manualScoreInput.value = state.lastCalc.suggestedScore.toFixed(1);
            }
        });
        els.btnSaveManual?.addEventListener('click', () => saveCurrentStudentToQueue(true));

        els.btnBatchCalc?.addEventListener('click', async () => {
            if (!state.fromDate || !state.toDate) {
                showAlert('Vui lòng chọn khung thời gian ở Bước 1 trước.', 'warning');
                return;
            }
            try {
                els.btnBatchCalc.disabled = true;
                const res = await apiPost('/Grades/BatchDryRunAttendanceScoresToRedis', {
                    classId: state.classId,
                    semester: state.semester,
                    fromDate: state.fromDate,
                    toDate: state.toDate,
                    formula: state.formula,
                    onlyMissingStudents: els.onlyMissingCheck ? els.onlyMissingCheck.checked : true,
                    isDryRun: state.isDryRun,
                    attendanceColumnWeight: state.attendanceColumnWeight || 1,
                    isAssumedWeight: state.isAssumedWeight
                });
                const added = res.data || [];
                added.forEach(item => {
                    const idx = state.reviewQueue.findIndex(x => Number(x.studentId) === Number(item.studentId));
                    if (idx >= 0) state.reviewQueue[idx] = item;
                    else state.reviewQueue.push(item);
                });
                renderReviewQueue();
                showAlert(res.message, 'success');
                await loadStudents();
            } catch (err) {
                showAlert(err.message, 'danger');
            } finally {
                els.btnBatchCalc.disabled = false;
            }
        });

        const queueClickHandler = async (e) => {
            const btn = e.target.closest('button');
            if (!btn) return;
            const sid = parseInt(btn.dataset.sid, 10);
            if (!sid) return;

            if (btn.classList.contains('asr-q-remove')) {
                try {
                    const res = await apiPost('/Grades/RemoveAttendanceReviewItemFromRedis', {
                        classId: state.classId,
                        semester: state.semester,
                        studentId: sid,
                        isDryRun: state.isDryRun
                    });
                    state.reviewQueue = state.reviewQueue.filter(x => Number(x.studentId) !== sid);
                    renderReviewQueue();
                    showAlert(res.message, 'info');
                    await loadStudents();
                } catch (err) {
                    showAlert(err.message, 'danger');
                }
            } else if (btn.classList.contains('asr-q-edit')) {
                if (els.onlyMissingCheck && els.onlyMissingCheck.checked) {
                    els.onlyMissingCheck.checked = false;
                }
                state.selectedStudentId = sid;
                await loadStudents();
                const existingItem = state.reviewQueue.find(x => Number(x.studentId) === sid);
                if (existingItem && existingItem.isManualOverride && els.manualPanel) {
                    els.manualPanel.classList.remove('d-none');
                    if (els.manualScoreInput) els.manualScoreInput.value = Number(existingItem.finalDryRunScore).toFixed(1);
                    if (els.manualNoteInput) els.manualNoteInput.value = existingItem.manualNote || '';
                }
                els.studentSelect?.scrollIntoView({ behavior: 'smooth', block: 'center' });
            }
        };

        els.queueTableBody?.addEventListener('click', queueClickHandler);
        els.queueMobileList?.addEventListener('click', queueClickHandler);

        els.btnCommitDb?.addEventListener('click', async () => {
            if (state.reviewQueue.length === 0) return;
            const confirmed = window.confirm(
                `Xác nhận chốt lưu chính thức điểm Chuyên cần cho ${state.reviewQueue.length} học sinh vào Sổ điểm Học kỳ ${state.semester} và tự động tính lại ĐTB Học kỳ?`
            );
            if (!confirmed) return;

            try {
                els.btnCommitDb.disabled = true;
                const res = await apiPost('/Grades/SaveAttendanceScoresToGradebook', {
                    classId: state.classId,
                    semester: state.semester,
                    fromDryRun: state.isDryRun,
                    formulaSnapshot: state.formula
                });
                state.reviewQueue = [];
                state.isDryRun = false;
                showAlert(res.message, 'success');
                await loadInitialState(false);
            } catch (err) {
                showAlert(err.message, 'danger');
            } finally {
                els.btnCommitDb.disabled = state.reviewQueue.length === 0;
            }
        });

        els.btnEndDryRun?.addEventListener('click', async () => {
            const confirmed = window.confirm('Kết thúc phiên Dry-run và xóa sạch toàn bộ dữ liệu tạm trên Redis (KHÔNG lưu vào Database)?');
            if (!confirmed) return;

            try {
                const res = await apiPost('/Grades/EndAttendanceDryRun', {
                    classId: state.classId,
                    semester: state.semester
                });
                state.reviewQueue = [];
                if (state.canSaveRealToDb) {
                    state.isDryRun = false;
                }
                showAlert(res.message, 'info');
                await loadInitialState(state.isDryRun);
            } catch (err) {
                showAlert(err.message, 'danger');
            }
        });
    }

    bindEvents();
    loadInitialState(state.isDryRun);
})();
