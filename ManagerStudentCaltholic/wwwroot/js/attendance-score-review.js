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

    function createDefaultParishRule(includeSundayMass = true) {
        return {
            autoExemptLowerKhaiTam: true,
            classRule: {
                baseScore: 10.0,
                excusedTiers: [
                    { minAbsent: 0, maxAbsent: 2, score: 10.0 },
                    { minAbsent: 3, maxAbsent: 3, score: 9.25 },
                    { minAbsent: 4, maxAbsent: 4, score: 8.50 },
                    { minAbsent: 5, maxAbsent: 5, score: 7.75 },
                    { minAbsent: 6, maxAbsent: 6, score: 7.00 },
                    { minAbsent: 7, maxAbsent: 7, score: 6.00 },
                    { minAbsent: 8, maxAbsent: 8, score: 5.00 },
                    { minAbsent: 9, maxAbsent: 9, score: 4.00 }
                ],
                extraExcusedPenaltyPerSession: 0.0,
                unexcusedTiers: [
                    { absentCount: 1, score: 8.0, remindedScore: 9.0 },
                    { absentCount: 2, score: 6.0, remindedScore: 7.0 },
                    { absentCount: 3, score: 4.0, remindedScore: 5.0 }
                ],
                extraUnexcusedPenaltyPerSession: 2.0,
                latePenaltyPerSession: 0.0,
                excusedAlertThreshold: 9,
                unexcusedParentAlertThreshold: 2,
                unexcusedBoardAlertThreshold: 3
            },
            sundayMassRule: {
                includeSundayMass: includeSundayMass,
                excludeBeforeDate: null,
                nonLinedUpDivisor: 2,
                minScoreWhenAnyAttended: 1.0,
                tiers: [
                    { minEffective: 12, maxEffective: 999, score: 10.0 },
                    { minEffective: 11, maxEffective: 11, score: 9.0 },
                    { minEffective: 10, maxEffective: 10, score: 8.0 },
                    { minEffective: 9, maxEffective: 9, score: 7.0 },
                    { minEffective: 8, maxEffective: 8, score: 6.0 },
                    { minEffective: 7, maxEffective: 7, score: 5.0 },
                    { minEffective: 6, maxEffective: 6, score: 4.0 },
                    { minEffective: 5, maxEffective: 5, score: 3.0 },
                    { minEffective: 4, maxEffective: 4, score: 2.0 },
                    { minEffective: 1, maxEffective: 3, score: 1.0 },
                    { minEffective: 0, maxEffective: 0, score: 0.0 }
                ]
            },
            thursdayBonusRule: {
                enabled: true,
                pointsPerSession: 0.25,
                maxBonusPoints: 2.50,
                giftMinSessions: 11,
                applyMode: 'ADD_TO_ATTENDANCE_AVG'
            }
        };
    }

    const state = {
        academicYearId: parseInt(root.dataset.academicYearId, 10) || 0,
        classId: parseInt(root.dataset.classId, 10) || 0,
        semester: parseInt(root.dataset.semester, 10) === 2 ? 2 : 1,
        isAdmin: root.dataset.isAdmin === 'true',
        canManageSample: root.dataset.canManageSample === 'true',
        isLocked: root.dataset.isLocked === 'true',
        forceDryRun: root.dataset.forceDryrun === 'true',
        isDryRun: root.dataset.initialDryrun === 'true',
        isMobile: root.dataset.isMobile === 'true',
        canSaveRealToDb: false,
        hasAttendanceColumnInDb: false,
        attendanceColumnWeight: 2,
        isAssumedWeight: false,
        fromDate: '',
        toDate: '',
        formula: null,
        formulaSource: null,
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

        // Step 2: FEAT-ATT-SAMPLE
        formulaSourceBadge: document.getElementById('asrFormulaSourceBadge'),
        btnViewSamplePdf: document.getElementById('asrBtnViewSamplePdf'),
        btnResetToSample: document.getElementById('asrBtnResetToSample'),
        btnOpenParishSampleAdmin: document.getElementById('asrBtnOpenParishSampleAdmin'),
        formulaModeSelect: document.getElementById('asrFormulaModeSelect'),
        legacyBaseWrap: document.getElementById('asrLegacyBaseWrap'),
        baseScore: document.getElementById('asrBaseScore'),
        roundingDecimals: document.getElementById('asrRoundingDecimals'),
        btnSaveFormula: document.getElementById('asrBtnSaveFormula'),
        formulaHelpNote: document.getElementById('asrFormulaHelpNote'),
        formulaWarnings: document.getElementById('asrFormulaWarnings'),
        parishRuleContainer: document.getElementById('asrParishRuleContainer'),
        criteriaContainer: document.getElementById('asrCriteriaContainer'),

        // Step 3
        progressBadge: document.getElementById('asrProgressBadge'),
        studentSearch: document.getElementById('asrStudentSearch'),
        onlyMissingCheck: document.getElementById('asrOnlyMissingCheck'),
        studentSelect: document.getElementById('asrStudentSelect'),
        studentMetaNote: document.getElementById('asrStudentMetaNote'),

        // Step 4
        suggestedScoreValue: document.getElementById('asrSuggestedScoreValue'),
        clampBadge: document.getElementById('asrClampBadge'),
        thuGiftBadge: document.getElementById('asrThuGiftBadge'),
        subScoresStrip: document.getElementById('asrSubScoresStrip'),
        subClassScore: document.getElementById('asrSubClassScore'),
        subSunMassScore: document.getElementById('asrSubSunMassScore'),
        subAvgBeforeBonus: document.getElementById('asrSubAvgBeforeBonus'),
        subThuBonusScore: document.getElementById('asrSubThuBonusScore'),
        remindedWrap: document.getElementById('asrRemindedWrap'),
        remindedCheck: document.getElementById('asrUnexcusedRemindedCheck'),
        disciplineAlerts: document.getElementById('asrDisciplineAlerts'),
        previewAvg: document.getElementById('asrPreviewSemesterAvg'),
        previewRank: document.getElementById('asrPreviewRank'),
        breakdownText: document.getElementById('asrBreakdownText'),
        btnSaveSingle: document.getElementById('asrBtnSaveSingle'),
        btnSaveSingleLabel: document.getElementById('asrBtnSaveSingleLabel'),
        btnToggleManual: document.getElementById('asrBtnToggleManual'),
        btnBatchCalc: document.getElementById('asrBtnBatchCalc'),
        manualPanel: document.getElementById('asrManualOverridePanel'),
        manualClassScoreInput: document.getElementById('asrManualClassScoreInput'),
        manualSunMassScoreInput: document.getElementById('asrManualSunMassScoreInput'),
        manualThuBonusInput: document.getElementById('asrManualThuBonusInput'),
        manualScoreInput: document.getElementById('asrManualScoreInput'),
        manualNoteInput: document.getElementById('asrManualNoteInput'),
        btnSaveManual: document.getElementById('asrBtnSaveManual'),

        // Step 5
        queueCountBadge: document.getElementById('asrQueueCountBadge'),
        queueTableBody: document.getElementById('asrQueueTableBody'),
        queueMobileList: document.getElementById('asrQueueMobileList'),
        btnCommitDb: document.getElementById('asrBtnCommitDb'),
        btnCommitLabel: document.getElementById('asrBtnCommitLabel'),
        btnEndDryRun: document.getElementById('asrBtnEndDryRun'),
        adminOnlyNotice: document.getElementById('asrAdminOnlyNotice'),

        // Modals
        weightModalEl: document.getElementById('asrWeightPrecheckModal'),
        precheckDryRunNote: document.getElementById('asrPrecheckDryRunNote'),
        btnConfirmWeight: document.getElementById('asrBtnConfirmWeight'),
        pdfModalEl: document.getElementById('asrReferencePdfModal'),
        pdfModalTitle: document.getElementById('asrPdfModalTitle'),
        pdfIframe: document.getElementById('asrPdfIframe'),
        pdfOpenTabLink: document.getElementById('asrPdfOpenTabLink'),
        pdfDownloadLink: document.getElementById('asrPdfDownloadLink'),
        adminSampleModalEl: document.getElementById('asrParishSampleModal'),
        adminSampleSemLabel: document.getElementById('asrAdminSampleSemLabel'),
        currentSamplePdfInfo: document.getElementById('asrCurrentSamplePdfInfo'),
        samplePdfInput: document.getElementById('asrSamplePdfInput'),
        btnSaveParishSample: document.getElementById('asrBtnSaveParishSample')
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

    function clamp(v, min, max) {
        return Math.min(max, Math.max(min, v));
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

    function isParishStandardMode() {
        return (state.formula?.formulaMode || 'PARISH_STANDARD').toUpperCase() === 'PARISH_STANDARD';
    }

    function resolveExcusedClassScore(count, baseScore, cr) {
        if (count <= 0) return baseScore;
        const tiers = cr.excusedTiers || [];
        if (tiers.length === 0) return baseScore;
        const match = tiers.find(t => count >= Number(t.minAbsent) && count <= Number(t.maxAbsent));
        if (match) return clamp(Number(match.score), 0, 10);
        const highest = [...tiers].sort((a, b) => Number(b.maxAbsent) - Number(a.maxAbsent))[0];
        if (count > Number(highest.maxAbsent)) {
            const extra = count - Number(highest.maxAbsent);
            return clamp(Number(highest.score) - extra * Number(cr.extraExcusedPenaltyPerSession || 0), 0, 10);
        }
        return baseScore;
    }

    function resolveUnexcusedClassScore(count, remindedOnTime, baseScore, cr) {
        if (count <= 0) return baseScore;
        const tiers = cr.unexcusedTiers || [];
        if (tiers.length === 0) {
            return clamp(baseScore - count * Number(cr.extraUnexcusedPenaltyPerSession || 0), 0, 10);
        }
        const match = tiers.find(t => Number(t.absentCount) === count);
        if (match) {
            return clamp(Number(remindedOnTime ? match.remindedScore : match.score), 0, 10);
        }
        const highest = [...tiers].sort((a, b) => Number(b.absentCount) - Number(a.absentCount))[0];
        if (count > Number(highest.absentCount)) {
            const extra = count - Number(highest.absentCount);
            const anchor = Number(remindedOnTime ? highest.remindedScore : highest.score);
            return clamp(anchor - extra * Number(cr.extraUnexcusedPenaltyPerSession || 0), 0, 10);
        }
        return baseScore;
    }

    function resolveSundayMassScore(effectiveSessions, mr) {
        const tiers = mr.tiers || [];
        if (tiers.length === 0) return 0;
        const match = tiers.find(t => effectiveSessions >= Number(t.minEffective) && effectiveSessions <= Number(t.maxEffective));
        if (match) return clamp(Number(match.score), 0, 10);
        const highest = [...tiers].sort((a, b) => Number(b.maxEffective) - Number(a.maxEffective))[0];
        if (effectiveSessions > Number(highest.maxEffective)) return clamp(Number(highest.score), 0, 10);
        return 0;
    }

    function calculateParishStandardScore(stats, formula) {
        const pr = formula.parishRule || createDefaultParishRule(true);
        const cr = pr.classRule || {};
        const mr = pr.sundayMassRule || {};
        const tr = pr.thursdayBonusRule || {};
        const alerts = [];

        const baseClass = clamp(Number(cr.baseScore ?? 10), 0, 10);
        const excusedCnt = Math.max(0, Number(stats?.sundayClassAbsentExcused || 0));
        const unexcusedCnt = Math.max(0, Number(stats?.sundayClassAbsentUnexcused || 0));
        const lateCnt = Math.max(0, Number(stats?.sundayClassLate || 0));
        const reminded = !!stats?.sundayClassUnexcusedRemindedOnTime;

        const excusedScore = resolveExcusedClassScore(excusedCnt, baseClass, cr);
        const excusedPenalty = Math.max(0, baseClass - excusedScore);

        const unexcusedScore = resolveUnexcusedClassScore(unexcusedCnt, reminded, baseClass, cr);
        const unexcusedPenalty = Math.max(0, baseClass - unexcusedScore);

        const latePenalty = Math.max(0, lateCnt * Number(cr.latePenaltyPerSession || 0));
        const classScore = clamp(roundAwayFromZero(baseClass - excusedPenalty - unexcusedPenalty - latePenalty, 2), 0, 10);

        if (excusedCnt >= Number(cr.excusedAlertThreshold ?? 9)) {
            alerts.push(`Vắng học Giáo lý có phép ${excusedCnt} buổi (≥ ${cr.excusedAlertThreshold ?? 9}): Báo Trưởng khối & Phó chuyên môn hướng dẫn xử lý.`);
        }
        if (unexcusedCnt >= Number(cr.unexcusedBoardAlertThreshold ?? 3)) {
            alerts.push(`Vắng học Giáo lý không phép ${unexcusedCnt} buổi (≥ ${cr.unexcusedBoardAlertThreshold ?? 3}): Báo Trưởng khối & Phó chuyên môn mời TN và PH gặp Cha Đặc trách.`);
        } else if (unexcusedCnt >= Number(cr.unexcusedParentAlertThreshold ?? 2)) {
            alerts.push(`Vắng học Giáo lý không phép ${unexcusedCnt} buổi (≥ ${cr.unexcusedParentAlertThreshold ?? 2}): Cần thông báo ngay cho Phụ huynh.`);
        }

        let sunMassScore = null;
        let effectiveSun = 0;
        const includeSun = mr.includeSundayMass !== false;

        if (includeSun) {
            const linedUp = Math.max(0, Number(stats?.sundayMassLinedUp || 0));
            const nonLinedUp = Math.max(0, Number(stats?.sundayMassPresent || 0)) + Math.max(0, Number(stats?.sundayMassLate || 0));
            const divisor = Math.max(1, parseInt(mr.nonLinedUpDivisor || 2, 10));
            effectiveSun = linedUp + Math.floor(nonLinedUp / divisor);

            if (linedUp === 0 && nonLinedUp === 0) {
                sunMassScore = 0.0;
                alerts.push('Không xếp hàng và không tham dự Thánh lễ CN buổi nào (0 điểm cột Đi lễ): Cần kịp thời trao đổi với PH.');
            } else if (effectiveSun === 0 && nonLinedUp > 0) {
                sunMassScore = clamp(Number(mr.minScoreWhenAnyAttended ?? 1.0), 0, 10);
            } else {
                sunMassScore = resolveSundayMassScore(effectiveSun, mr);
            }
        }

        const avgBeforeBonus = includeSun && sunMassScore !== null
            ? roundAwayFromZero((classScore + sunMassScore) / 2.0, 2)
            : classScore;

        const thuPresent = Math.max(0, Number(stats?.thursdayMassPresent || 0));
        const thuBonus = tr.enabled !== false
            ? Math.min(Math.max(0, Number(tr.maxBonusPoints ?? 2.5)), roundAwayFromZero(thuPresent * Math.max(0, Number(tr.pointsPerSession ?? 0.25)), 2))
            : 0.0;
        const eligibleGift = tr.enabled !== false && thuPresent >= Number(tr.giftMinSessions ?? 11);

        const decimals = Number(formula.roundingDecimals) === 1 ? 1 : 2;
        const rawFinal = avgBeforeBonus + thuBonus;
        const rounded = roundAwayFromZero(rawFinal, decimals);
        const clampedZero = rounded < 0;
        const clampedMax = rounded > 10;
        const finalScore = clamp(rounded, 0, 10);

        const unexcusedTag = unexcusedCnt > 0 && reminded ? ' (KP nhắc xin đúng hạn)' : '';
        const sunPart = includeSun && sunMassScore !== null
            ? `CC Lễ CN: ${sunMassScore.toFixed(2)} (${effectiveSun} buổi QĐ)`
            : 'CC Lễ CN: Miễn';
        const avgPart = includeSun
            ? `TB: ${avgBeforeBonus.toFixed(2)}`
            : `TB: ${avgBeforeBonus.toFixed(2)} (chỉ Đi học)`;
        const thuPart = tr.enabled !== false
            ? `Cộng Lễ T5: +${thuBonus.toFixed(2)} (${thuPresent} buổi)`
            : 'Cộng Lễ T5: Tắt';
        const clampText = clampedMax
            ? ' (Trần 10.0 - điểm dư không cộng dồn HK sau)'
            : clampedZero ? ' (Chặn dưới >= 0.0)' : '';

        return {
            isParishStandard: true,
            classAttendanceScore: classScore,
            sundayMassAttendanceScore: sunMassScore,
            attendanceAverageBeforeBonus: avgBeforeBonus,
            thursdayBonusScore: thuBonus,
            sundayMassIncluded: includeSun,
            effectiveSundayMassSessions: effectiveSun,
            eligibleForThursdayGift: eligibleGift,
            unexcusedRemindedOnTime: reminded,
            suggestedScore: finalScore,
            wasClampedToZero: clampedZero,
            wasClampedToMax: clampedMax,
            breakdown: `CC Đi học: ${classScore.toFixed(2)}${unexcusedTag} | ${sunPart} => ${avgPart} | ${thuPart} => Chuyên cần: ${finalScore.toFixed(decimals)}/10${clampText}`,
            warnings: [],
            disciplineAlerts: alerts
        };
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

    function calculateHybridLegacyScore(stats, formula) {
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
                    if ((cond.operator || '').toUpperCase() === 'LESS_THAN' && Number(cond.value) >= 1) {
                        warnings.push(`Lưu ý (${c.label}): Điều kiện < ${cond.value} bao gồm cả trường hợp 0 buổi.`);
                    }
                    if (evaluateCondition(count, cond)) {
                        const sign = (cond.operation || '').toUpperCase() === 'SUBTRACT' ? -1 : 1;
                        matched.push(Number(cond.points || 0) * sign);
                    }
                });
                if (matched.length > 0) {
                    const mode = (cg.matchMode || 'BEST_SINGLE_MATCH').toUpperCase();
                    if (mode === 'FIRST_MATCH') cDelta += matched[0];
                    else if (mode === 'SUM_ALL_MATCHED') cDelta += matched.reduce((acc, v) => acc + v, 0);
                    else {
                        matched.sort((a, b) => (Math.abs(b) - Math.abs(a)) || (b - a));
                        cDelta += matched[0];
                    }
                }
            }

            totalDelta += cDelta;
            const shortName = c.id === 'thursday_mass' ? 'Lễ T5' : c.id === 'sunday_class' ? 'Học CN' : c.id === 'sunday_mass' ? 'Lễ CN' : c.label;
            parts.push(`${shortName}: ${cDelta >= 0 ? '+' : ''}${Number(cDelta.toFixed(2))}`);
        });

        const decimals = Number(formula.roundingDecimals) === 2 ? 2 : 1;
        const raw = base + totalDelta;
        const rounded = roundAwayFromZero(raw, decimals);
        const clampedZero = rounded < 0;
        const clampedMax = rounded > 10;
        const finalScore = clamp(rounded, 0, 10);
        const clampText = clampedZero ? ' (Chặn dưới >= 0.0)' : clampedMax ? ' (Chặn trên <= 10.0)' : '';
        parts.push(`Gợi ý: ${finalScore.toFixed(decimals)}/10${clampText}`);

        return {
            isParishStandard: false,
            classAttendanceScore: null,
            sundayMassAttendanceScore: null,
            attendanceAverageBeforeBonus: null,
            thursdayBonusScore: 0,
            sundayMassIncluded: true,
            effectiveSundayMassSessions: 0,
            eligibleForThursdayGift: false,
            unexcusedRemindedOnTime: false,
            suggestedScore: finalScore,
            wasClampedToZero: clampedZero,
            wasClampedToMax: clampedMax,
            breakdown: parts.join(' | '),
            warnings: Array.from(new Set(warnings)),
            disciplineAlerts: []
        };
    }

    function calculateScore(stats, formula) {
        if (!formula) {
            return {
                isParishStandard: false, suggestedScore: 0, classAttendanceScore: null,
                sundayMassAttendanceScore: null, attendanceAverageBeforeBonus: null,
                thursdayBonusScore: 0, sundayMassIncluded: true, effectiveSundayMassSessions: 0,
                eligibleForThursdayGift: false, unexcusedRemindedOnTime: false,
                wasClampedToZero: false, wasClampedToMax: false, breakdown: '', warnings: [], disciplineAlerts: []
            };
        }
        return (formula.formulaMode || '').toUpperCase() === 'PARISH_STANDARD' && formula.parishRule
            ? calculateParishStandardScore(stats, formula)
            : calculateHybridLegacyScore(stats, formula);
    }

    function computePreviewAverage(student, attendanceScore) {
        if (!student || attendanceScore === null || attendanceScore === undefined || isNaN(attendanceScore)) {
            return { avg: null, rank: 'Chưa đủ điểm' };
        }
        const weight = Math.max(1, Number(state.attendanceColumnWeight || 2));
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

    function updateFormulaSourceUi() {
        const src = state.formulaSource || {};
        if (els.formulaSourceBadge) {
            if (src.isClassCustom) {
                els.formulaSourceBadge.className = 'badge bg-warning-subtle text-warning-emphasis border border-warning-subtle rounded-pill px-3 py-1';
                els.formulaSourceBadge.innerHTML = `<i class="bi bi-pencil-fill me-1"></i>${escapeHtml(src.scopeLabel || 'Tùy chỉnh riêng của lớp')}`;
            } else if (src.hasParishSample) {
                els.formulaSourceBadge.className = 'badge bg-success-subtle text-success-emphasis border border-success-subtle rounded-pill px-3 py-1';
                els.formulaSourceBadge.innerHTML = `<i class="bi bi-patch-check-fill me-1"></i>${escapeHtml(src.scopeLabel || 'Đang dùng: Mẫu chuẩn Giáo xứ')}`;
            } else {
                els.formulaSourceBadge.className = 'badge bg-secondary-subtle text-secondary-emphasis border rounded-pill px-3 py-1';
                els.formulaSourceBadge.innerHTML = `<i class="bi bi-bookmark-check me-1"></i>${escapeHtml(src.scopeLabel || 'Mặc định hệ thống')}`;
            }
        }

        if (els.btnViewSamplePdf) {
            els.btnViewSamplePdf.classList.toggle('d-none', !src.referencePdfFileId);
        }

        if (els.btnResetToSample) {
            els.btnResetToSample.classList.toggle('d-none', !(src.isClassCustom && src.canCustomizeClassFormula));
        }

        if (els.btnOpenParishSampleAdmin) {
            els.btnOpenParishSampleAdmin.classList.toggle('d-none', !(state.canManageSample || src.canManageParishSample));
        }

        if (els.adminSampleSemLabel) {
            els.adminSampleSemLabel.textContent = String(state.semester);
        }

        if (els.currentSamplePdfInfo) {
            if (src.referencePdfFileId && src.referencePdfUrl) {
                els.currentSamplePdfInfo.innerHTML = `<i class="bi bi-file-earmark-pdf-fill text-danger me-1"></i><a href="${escapeHtml(src.referencePdfUrl)}" target="_blank" rel="noopener" class="fw-semibold">${escapeHtml(src.referencePdfFileName || 'Quy định mẫu.pdf')}</a>`;
            } else {
                els.currentSamplePdfInfo.textContent = 'Chưa đính kèm file PDF quy định nào cho học kỳ này.';
            }
        }
    }

    function updateModeUi() {
        if (els.dryRunBanner) els.dryRunBanner.classList.toggle('d-none', !state.isDryRun);
        if (els.lockedBadge) els.lockedBadge.classList.toggle('d-none', !state.isLocked);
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
        if (els.weightBadge) els.weightBadge.textContent = weightLabel;

        if (els.btnSaveSingleLabel) {
            els.btnSaveSingleLabel.textContent = state.isDryRun ? 'Lưu tạm (vào Redis Dry-run)' : 'Lưu điểm (Đưa vào Bước 5)';
        }

        const count = state.reviewQueue.length;
        if (els.queueCountBadge) els.queueCountBadge.textContent = `${count} học sinh`;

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
        if (els.btnEndDryRun) els.btnEndDryRun.classList.toggle('d-none', !state.isDryRun);
        if (els.adminOnlyNotice) els.adminOnlyNotice.classList.toggle('d-none', canCommit);

        updateFormulaSourceUi();
    }

    function renderFormulaEditor() {
        if (!state.formula) return;
        const parishMode = isParishStandardMode();

        if (els.formulaModeSelect) els.formulaModeSelect.value = parishMode ? 'PARISH_STANDARD' : 'HYBRID_LEGACY';
        if (els.legacyBaseWrap) els.legacyBaseWrap.classList.toggle('d-none', parishMode);
        if (els.roundingDecimals) els.roundingDecimals.value = String(Number(state.formula.roundingDecimals) === 1 ? 1 : 2);
        if (els.parishRuleContainer) els.parishRuleContainer.classList.toggle('d-none', !parishMode);
        if (els.criteriaContainer) els.criteriaContainer.classList.toggle('d-none', parishMode);

        if (els.formulaHelpNote) {
            els.formulaHelpNote.innerHTML = parishMode
                ? '<i class="bi bi-info-circle-fill text-primary me-1"></i><strong>Điểm Chuyên cần</strong> = TB cộng <strong>(CC Đi học + CC Đi lễ CN) / 2</strong> (Tiền KT, KT 1A, 1B chỉ tính CC Đi học) <strong>+ Cộng Lễ Thứ 5</strong> (chặn tối đa <strong>10.0</strong>, điểm dư không cộng dồn HK sau).'
                : '<i class="bi bi-shield-check text-success me-1"></i>Chế độ Hybrid cũ: kết hợp <strong>Loại 1 (Theo từng buổi)</strong> + <strong>Loại 2 (Điều kiện <code>=</code>, <code>Từ-Đến</code>, <code>&gt;</code>, <code>&lt;</code>)</strong>. Kẹp <strong>[0.0, 10.0]</strong>.';
        }

        if (parishMode) {
            if (!state.formula.parishRule) state.formula.parishRule = createDefaultParishRule(!state.formulaSource?.isSundayMassExemptDefault);
            renderParishStandardEditor();
        } else {
            renderLegacyCriteriaEditor();
        }
        recalculateCurrentStudent();
    }

    function renderParishStandardEditor() {
        if (!els.parishRuleContainer) return;
        const pr = state.formula.parishRule;
        const cr = pr.classRule;
        const mr = pr.sundayMassRule;
        const tr = pr.thursdayBonusRule;

        const excusedRows = (cr.excusedTiers || []).map((t, idx) => `
            <tr>
                <td class="text-center small">${t.minAbsent === t.maxAbsent ? `Buổi ${t.minAbsent}` : `Buổi ${t.minAbsent}–${t.maxAbsent}`}</td>
                <td><input type="number" class="form-control form-control-sm text-center asr-pr-exc-score" data-idx="${idx}" min="0" max="10" step="0.25" value="${Number(t.score)}" /></td>
            </tr>`).join('');

        const unexcusedRows = (cr.unexcusedTiers || []).map((t, idx) => `
            <tr>
                <td class="text-center small">${t.absentCount} buổi</td>
                <td><input type="number" class="form-control form-control-sm text-center asr-pr-unexc-score" data-idx="${idx}" min="0" max="10" step="0.5" value="${Number(t.score)}" /></td>
                <td><input type="number" class="form-control form-control-sm text-center asr-pr-unexc-rem" data-idx="${idx}" min="0" max="10" step="0.5" value="${Number(t.remindedScore)}" /></td>
            </tr>`).join('');

        const massRows = (mr.tiers || []).map((t, idx) => {
            const label = t.maxEffective >= 100 ? `≥ ${t.minEffective} buổi` : t.minEffective === t.maxEffective ? `${t.minEffective} buổi` : `${t.minEffective}–${t.maxEffective} buổi`;
            return `
                <tr>
                    <td class="text-center small">${label}</td>
                    <td><input type="number" class="form-control form-control-sm text-center asr-pr-mass-score" data-idx="${idx}" min="0" max="10" step="0.5" value="${Number(t.score)}" /></td>
                </tr>`;
        }).join('');

        const card1Body = `
            <div class="d-flex justify-content-between align-items-center mb-2">
                <span class="small fw-semibold">Điểm gốc</span>
                <input type="number" id="asrPrClassBase" class="form-control form-control-sm text-center" style="width: 78px;" min="0" max="10" step="0.5" value="${Number(cr.baseScore ?? 10)}" />
            </div>
            <div class="small fw-semibold text-secondary mb-1">A. Bảng nghỉ Có phép</div>
            <div class="table-responsive mb-2" style="max-height: 210px;">
                <table class="table table-sm table-bordered mb-0 align-middle">
                    <thead class="table-light text-center small"><tr><th>Số buổi CP</th><th>Điểm</th></tr></thead>
                    <tbody>${excusedRows}</tbody>
                </table>
            </div>
            <div class="small fw-semibold text-secondary mb-1">B. Bảng nghỉ Không phép</div>
            <div class="table-responsive mb-2">
                <table class="table table-sm table-bordered mb-0 align-middle">
                    <thead class="table-light text-center small"><tr><th>Số buổi KP</th><th>Không xin</th><th>Nhắc đúng hạn</th></tr></thead>
                    <tbody>${unexcusedRows}</tbody>
                </table>
            </div>
            <div class="d-flex justify-content-between align-items-center small">
                <span>Trừ đi trễ / buổi:</span>
                <input type="number" id="asrPrClassLate" class="form-control form-control-sm text-center" style="width: 72px;" min="0" max="5" step="0.1" value="${Number(cr.latePenaltyPerSession || 0)}" />
            </div>`;

        const exemptNote = state.formulaSource?.isSundayMassExemptDefault
            ? `<div class="alert alert-warning py-1 px-2 small mb-2"><i class="bi bi-exclamation-circle me-1"></i>Lớp thuộc diện miễn Lễ CN (Tiền KT / KT 1A, 1B).</div>`
            : '';

        const card2Body = `
            ${exemptNote}
            <div class="form-check form-switch mb-2">
                <input class="form-check-input" type="checkbox" id="asrPrIncludeSunMass" ${mr.includeSundayMass !== false ? 'checked' : ''} />
                <label class="form-check-label small fw-semibold" for="asrPrIncludeSunMass">Áp dụng cột Đi lễ Chúa Nhật</label>
            </div>
            <div class="${mr.includeSundayMass !== false ? '' : 'opacity-50'}">
                <div class="d-flex justify-content-between align-items-center mb-2 small">
                    <span>Số buổi không XH = 1 buổi chuẩn:</span>
                    <input type="number" id="asrPrMassDivisor" class="form-control form-control-sm text-center" style="width: 68px;" min="1" max="5" value="${Number(mr.nonLinedUpDivisor || 2)}" />
                </div>
                <div class="mb-2">
                    <label for="asrPrMassExclBefore" class="form-label small mb-1">Bỏ qua Lễ CN trước ngày (tùy chọn):</label>
                    <input type="date" id="asrPrMassExclBefore" class="form-control form-control-sm" value="${escapeHtml(mr.excludeBeforeDate || '')}" />
                </div>
                <div class="table-responsive" style="max-height: 230px;">
                    <table class="table table-sm table-bordered mb-0 align-middle">
                        <thead class="table-light text-center small"><tr><th>Buổi quy đổi</th><th>Điểm</th></tr></thead>
                        <tbody>${massRows}</tbody>
                    </table>
                </div>
            </div>`;

        const card3Body = `
            <div class="form-check form-switch mb-2">
                <input class="form-check-input" type="checkbox" id="asrPrThuEnabled" ${tr.enabled !== false ? 'checked' : ''} />
                <label class="form-check-label small fw-semibold" for="asrPrThuEnabled">Bật cộng điểm Lễ Thứ 5</label>
            </div>
            <div class="${tr.enabled !== false ? '' : 'opacity-50'}">
                <div class="mb-2">
                    <label for="asrPrThuPts" class="form-label small mb-1">Cộng mỗi buổi Lễ Thứ 5 (điểm)</label>
                    <input type="number" id="asrPrThuPts" class="form-control form-control-sm asr-touch-44" min="0" max="5" step="0.05" value="${Number(tr.pointsPerSession ?? 0.25)}" />
                </div>
                <div class="mb-2">
                    <label for="asrPrThuMax" class="form-label small mb-1">Điểm cộng tối đa (trần)</label>
                    <input type="number" id="asrPrThuMax" class="form-control form-control-sm asr-touch-44" min="0" max="5" step="0.25" value="${Number(tr.maxBonusPoints ?? 2.5)}" />
                </div>
                <div class="mb-2">
                    <label for="asrPrThuGift" class="form-label small mb-1">Mốc nhận quà lưu niệm (số buổi)</label>
                    <input type="number" id="asrPrThuGift" class="form-control form-control-sm asr-touch-44" min="1" max="30" value="${Number(tr.giftMinSessions ?? 11)}" />
                </div>
                <div class="alert alert-success py-2 px-2 small mb-0 rounded-3">
                    <i class="bi bi-calculator me-1"></i>Điểm này được <strong>cộng vào TB Chuyên cần sau khi tính</strong>, chặn trần <strong>10.0</strong> (điểm dư không cộng dồn HK sau).
                </div>
            </div>`;

        if (state.isMobile) {
            els.parishRuleContainer.innerHTML = `
                <div class="accordion-item rounded-3 mb-2 border overflow-hidden">
                    <h2 class="accordion-header"><button class="accordion-button py-2 px-3 small fw-bold" type="button" data-bs-toggle="collapse" data-bs-target="#asrPrCol1">1. CC Đi học Giáo lý CN</button></h2>
                    <div id="asrPrCol1" class="accordion-collapse collapse show"><div class="accordion-body p-2">${card1Body}</div></div>
                </div>
                <div class="accordion-item rounded-3 mb-2 border overflow-hidden">
                    <h2 class="accordion-header"><button class="accordion-button collapsed py-2 px-3 small fw-bold" type="button" data-bs-toggle="collapse" data-bs-target="#asrPrCol2">2. CC Đi lễ Chúa Nhật</button></h2>
                    <div id="asrPrCol2" class="accordion-collapse collapse"><div class="accordion-body p-2">${card2Body}</div></div>
                </div>
                <div class="accordion-item rounded-3 mb-2 border overflow-hidden">
                    <h2 class="accordion-header"><button class="accordion-button collapsed py-2 px-3 small fw-bold" type="button" data-bs-toggle="collapse" data-bs-target="#asrPrCol3">3. Điểm cộng Lễ Thứ 5</button></h2>
                    <div id="asrPrCol3" class="accordion-collapse collapse"><div class="accordion-body p-2">${card3Body}</div></div>
                </div>`;
        } else {
            els.parishRuleContainer.innerHTML = `
                <div class="col-lg-4 col-md-12"><div class="asr-criterion-box h-100"><div class="fw-bold text-primary mb-2 pb-1 border-bottom"><i class="bi bi-book-half me-1"></i>1. CC Đi học Giáo lý CN</div>${card1Body}</div></div>
                <div class="col-lg-4 col-md-12"><div class="asr-criterion-box h-100"><div class="fw-bold text-warning-emphasis mb-2 pb-1 border-bottom"><i class="bi bi-sun-fill me-1"></i>2. CC Đi lễ Chúa Nhật</div>${card2Body}</div></div>
                <div class="col-lg-4 col-md-12"><div class="asr-criterion-box h-100"><div class="fw-bold text-success mb-2 pb-1 border-bottom"><i class="bi bi-gift-fill me-1"></i>3. Cộng Lễ Thứ 5</div>${card3Body}</div></div>`;
        }
    }

    function renderLegacyCriteriaEditor() {
        if (!els.criteriaContainer || !state.formula) return;
        const criteria = state.formula.criteria || [];
        if (els.baseScore) els.baseScore.value = Number(state.formula.baseScore ?? 10).toFixed(1);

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
                        <button type="button" class="btn btn-sm btn-outline-danger py-0 px-1 asr-ps-del" data-c="${cIdx}" data-r="${rIdx}">&times;</button>
                    </div>`;
            }).join('');

            const cg = c.conditionalRules || { enabled: false, targetStatus: opts[0].value, matchMode: 'BEST_SINGLE_MATCH', conditions: [] };
            const condStatusSelect = opts.map(o => `<option value="${o.value}" ${cg.targetStatus === o.value ? 'selected' : ''}>${escapeHtml(o.label)}</option>`).join('');
            const condsHtml = (cg.conditions || []).map((cond, idx) => {
                const op = (cond.operator || 'EQUALS').toUpperCase();
                return `
                    <div class="d-flex flex-wrap align-items-center gap-1 mb-1">
                        <select class="form-select form-select-sm asr-cond-op" data-c="${cIdx}" data-k="${idx}" style="width: 98px;">
                            <option value="EQUALS" ${op === 'EQUALS' ? 'selected' : ''}>Bằng (=)</option>
                            <option value="BETWEEN" ${op === 'BETWEEN' ? 'selected' : ''}>Khoảng</option>
                            <option value="GREATER_THAN" ${op === 'GREATER_THAN' ? 'selected' : ''}>Lớn (&gt;)</option>
                            <option value="LESS_THAN" ${op === 'LESS_THAN' ? 'selected' : ''}>Nhỏ (&lt;)</option>
                        </select>
                        ${op === 'BETWEEN'
                            ? `<input type="number" class="form-control form-control-sm asr-cond-min" data-c="${cIdx}" data-k="${idx}" min="0" value="${cond.minValue ?? 1}" style="width: 56px;" />
                               <span class="small">-</span>
                               <input type="number" class="form-control form-control-sm asr-cond-max" data-c="${cIdx}" data-k="${idx}" min="0" value="${cond.maxValue ?? 3}" style="width: 56px;" />`
                            : `<input type="number" class="form-control form-control-sm asr-cond-val" data-c="${cIdx}" data-k="${idx}" min="0" value="${cond.value ?? 0}" style="width: 64px;" />`}
                        <select class="form-select form-select-sm asr-cond-sign" data-c="${cIdx}" data-k="${idx}" style="width: 62px;">
                            <option value="ADD" ${cond.operation === 'ADD' ? 'selected' : ''}>+</option>
                            <option value="SUBTRACT" ${cond.operation === 'SUBTRACT' ? 'selected' : ''}>-</option>
                        </select>
                        <input type="number" class="form-control form-control-sm asr-cond-pts" data-c="${cIdx}" data-k="${idx}" min="0" max="10" step="0.05" value="${Number(cond.points || 0)}" style="width: 66px;" />
                        <button type="button" class="btn btn-sm btn-outline-danger py-0 px-1 asr-cond-del" data-c="${cIdx}" data-k="${idx}">&times;</button>
                    </div>`;
            }).join('');

            const inner = `
                <div class="mb-2">
                    <div class="d-flex justify-content-between align-items-center mb-1">
                        <span class="small fw-semibold text-secondary">A. Theo từng buổi</span>
                        <button type="button" class="btn btn-link btn-sm p-0 text-decoration-none asr-ps-add" data-c="${cIdx}">+ Thêm dòng</button>
                    </div>
                    ${psHtml || '<div class="small text-muted fst-italic">Chưa có quy tắc</div>'}
                </div>
                <div class="border-top pt-2">
                    <div class="d-flex justify-content-between align-items-center mb-1">
                        <label class="form-check-label small fw-semibold text-secondary">
                            <input type="checkbox" class="form-check-input me-1 asr-cg-enabled" data-c="${cIdx}" ${cg.enabled ? 'checked' : ''} />B. Điều kiện số buổi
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
                        ${condsHtml || '<div class="small text-muted fst-italic">Chưa có điều kiện</div>'}
                    </div>
                </div>`;

            html += state.isMobile
                ? `<div class="accordion-item rounded-3 mb-2 border overflow-hidden"><h2 class="accordion-header"><button class="accordion-button ${cIdx === 0 ? '' : 'collapsed'} py-2 px-3 small fw-bold" type="button" data-bs-toggle="collapse" data-bs-target="#asrCritCol${cIdx}"><input type="checkbox" class="form-check-input me-2 asr-crit-enabled" data-c="${cIdx}" ${c.enabled ? 'checked' : ''} onclick="event.stopPropagation()" />${escapeHtml(c.label)}</button></h2><div id="asrCritCol${cIdx}" class="accordion-collapse collapse ${cIdx === 0 ? 'show' : ''}"><div class="accordion-body p-2">${inner}</div></div></div>`
                : `<div class="col-lg-4 col-md-12"><div class="asr-criterion-box h-100"><div class="d-flex align-items-center mb-2 pb-1 border-bottom"><label class="form-check-label fw-bold text-dark"><input type="checkbox" class="form-check-input me-1 asr-crit-enabled" data-c="${cIdx}" ${c.enabled ? 'checked' : ''} />${escapeHtml(c.label)}</label></div>${inner}</div></div>`;
        });
        els.criteriaContainer.innerHTML = html;
    }

    function bindParishRuleEditorEvents() {
        els.parishRuleContainer?.addEventListener('change', (e) => {
            const t = e.target;
            const pr = state.formula?.parishRule;
            if (!pr) return;

            if (t.id === 'asrPrClassBase') pr.classRule.baseScore = clamp(Number(t.value || 0), 0, 10);
            else if (t.id === 'asrPrClassLate') pr.classRule.latePenaltyPerSession = Math.max(0, Number(t.value || 0));
            else if (t.classList.contains('asr-pr-exc-score')) pr.classRule.excusedTiers[Number(t.dataset.idx)].score = clamp(Number(t.value || 0), 0, 10);
            else if (t.classList.contains('asr-pr-unexc-score')) pr.classRule.unexcusedTiers[Number(t.dataset.idx)].score = clamp(Number(t.value || 0), 0, 10);
            else if (t.classList.contains('asr-pr-unexc-rem')) pr.classRule.unexcusedTiers[Number(t.dataset.idx)].remindedScore = clamp(Number(t.value || 0), 0, 10);
            else if (t.id === 'asrPrIncludeSunMass') { pr.sundayMassRule.includeSundayMass = t.checked; renderParishStandardEditor(); }
            else if (t.id === 'asrPrMassDivisor') pr.sundayMassRule.nonLinedUpDivisor = Math.max(1, parseInt(t.value || '2', 10));
            else if (t.id === 'asrPrMassExclBefore') pr.sundayMassRule.excludeBeforeDate = t.value || null;
            else if (t.classList.contains('asr-pr-mass-score')) pr.sundayMassRule.tiers[Number(t.dataset.idx)].score = clamp(Number(t.value || 0), 0, 10);
            else if (t.id === 'asrPrThuEnabled') { pr.thursdayBonusRule.enabled = t.checked; renderParishStandardEditor(); }
            else if (t.id === 'asrPrThuPts') pr.thursdayBonusRule.pointsPerSession = clamp(Number(t.value || 0), 0, 5);
            else if (t.id === 'asrPrThuMax') pr.thursdayBonusRule.maxBonusPoints = clamp(Number(t.value || 0), 0, 5);
            else if (t.id === 'asrPrThuGift') pr.thursdayBonusRule.giftMinSessions = Math.max(1, parseInt(t.value || '11', 10));

            recalculateCurrentStudent();
        });
    }

    function bindLegacyFormulaEditorEvents() {
        if (!els.criteriaContainer) return;
        els.criteriaContainer.addEventListener('change', (e) => {
            const t = e.target;
            const crit = state.formula?.criteria?.[Number(t.dataset.c)];
            if (!crit) return;

            if (t.classList.contains('asr-crit-enabled')) crit.enabled = t.checked;
            else if (t.classList.contains('asr-ps-enabled')) crit.perSessionRules[Number(t.dataset.r)].enabled = t.checked;
            else if (t.classList.contains('asr-ps-status')) crit.perSessionRules[Number(t.dataset.r)].targetStatus = t.value;
            else if (t.classList.contains('asr-ps-op')) crit.perSessionRules[Number(t.dataset.r)].operation = t.value;
            else if (t.classList.contains('asr-ps-pts')) crit.perSessionRules[Number(t.dataset.r)].pointsPerSession = Math.max(0, Number(t.value || 0));
            else if (t.classList.contains('asr-cg-enabled')) { crit.conditionalRules.enabled = t.checked; renderLegacyCriteriaEditor(); }
            else if (t.classList.contains('asr-cg-status')) crit.conditionalRules.targetStatus = t.value;
            else if (t.classList.contains('asr-cg-mode')) crit.conditionalRules.matchMode = t.value;
            else if (t.classList.contains('asr-cond-op')) {
                const cond = crit.conditionalRules.conditions[Number(t.dataset.k)];
                cond.operator = t.value;
                if (t.value === 'BETWEEN') { cond.minValue = cond.minValue ?? 1; cond.maxValue = cond.maxValue ?? 3; }
                else cond.value = cond.value ?? 0;
                renderLegacyCriteriaEditor();
            } else if (t.classList.contains('asr-cond-val')) crit.conditionalRules.conditions[Number(t.dataset.k)].value = Math.max(0, parseInt(t.value || '0', 10));
            else if (t.classList.contains('asr-cond-min')) crit.conditionalRules.conditions[Number(t.dataset.k)].minValue = Math.max(0, parseInt(t.value || '0', 10));
            else if (t.classList.contains('asr-cond-max')) crit.conditionalRules.conditions[Number(t.dataset.k)].maxValue = Math.max(0, parseInt(t.value || '0', 10));
            else if (t.classList.contains('asr-cond-sign')) crit.conditionalRules.conditions[Number(t.dataset.k)].operation = t.value;
            else if (t.classList.contains('asr-cond-pts')) crit.conditionalRules.conditions[Number(t.dataset.k)].points = Math.max(0, Number(t.value || 0));

            recalculateCurrentStudent();
        });

        els.criteriaContainer.addEventListener('click', (e) => {
            const btn = e.target.closest('button');
            if (!btn) return;
            const crit = state.formula?.criteria?.[Number(btn.dataset.c)];
            if (!crit) return;
            if (btn.classList.contains('asr-ps-add')) {
                crit.perSessionRules.push({ enabled: true, targetStatus: (STATUS_OPTIONS[crit.id] || STATUS_OPTIONS.sunday_class)[0].value, operation: 'ADD', pointsPerSession: 0.1 });
                renderLegacyCriteriaEditor();
            } else if (btn.classList.contains('asr-ps-del')) {
                crit.perSessionRules.splice(Number(btn.dataset.r), 1);
                renderLegacyCriteriaEditor();
            } else if (btn.classList.contains('asr-cond-add')) {
                crit.conditionalRules.enabled = true;
                crit.conditionalRules.conditions.push({ operator: 'BETWEEN', minValue: 1, maxValue: 3, operation: 'ADD', points: 0.5 });
                renderLegacyCriteriaEditor();
            } else if (btn.classList.contains('asr-cond-del')) {
                crit.conditionalRules.conditions.splice(Number(btn.dataset.k), 1);
                renderLegacyCriteriaEditor();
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
        container.innerHTML = `<svg viewBox="0 0 56 56" width="56" height="56"><circle cx="28" cy="28" r="${r}" fill="none" stroke="#e2e8f0" stroke-width="7"></circle><circle cx="28" cy="28" r="${r}" fill="none" stroke="#0f3562" stroke-width="7" stroke-dasharray="${dash.toFixed(1)} ${c.toFixed(1)}" transform="rotate(-90 28 28)"></circle><text x="28" y="32" text-anchor="middle" font-size="11" font-weight="700" fill="#0f3562">${pct}%</text></svg>`;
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
            if (els.subScoresStrip) els.subScoresStrip.classList.add('d-none');
            if (els.remindedWrap) els.remindedWrap.classList.add('d-none');
            if (els.disciplineAlerts) els.disciplineAlerts.classList.add('d-none');
            if (els.thuGiftBadge) els.thuGiftBadge.classList.add('d-none');
            if (els.btnSaveSingle) els.btnSaveSingle.disabled = true;
            return;
        }

        if (els.btnSaveSingle) els.btnSaveSingle.disabled = false;
        const s = st.stats || {};

        if (els.studentMetaNote) {
            const dbNote = st.hasExistingDbScore
                ? `Đã có điểm trong Sổ điểm: ${Number(st.existingDbAttendanceScore).toFixed(2)}`
                : 'Chưa có điểm chuyên cần trong Sổ điểm';
            els.studentMetaNote.textContent = `Mã: ${st.studentCode} • ${dbNote}`;
        }

        // Sync toggle reminded-on-time từ hàng đợi Redis nếu đã lưu
        const existingQueued = state.reviewQueue.find(q => Number(q.studentId) === Number(st.studentId));
        if (existingQueued && typeof existingQueued.unexcusedRemindedOnTime === 'boolean') {
            s.sundayClassUnexcusedRemindedOnTime = existingQueued.unexcusedRemindedOnTime;
        }

        if (els.remindedWrap && els.remindedCheck) {
            const showReminded = isParishStandardMode() && Number(s.sundayClassAbsentUnexcused || 0) > 0;
            els.remindedWrap.classList.toggle('d-none', !showReminded);
            els.remindedCheck.checked = !!s.sundayClassUnexcusedRemindedOnTime;
        }

        if (state.isMobile) {
            const t = document.getElementById('asrMobStatThu');
            const cl = document.getElementById('asrMobStatClass');
            const sm = document.getElementById('asrMobStatSunMass');
            if (t) t.textContent = `${s.thursdayMassPresent || 0} Có / ${s.thursdayMassAbsent || 0} Không`;
            if (cl) cl.textContent = `${s.sundayClassPresent || 0} Có - ${s.sundayClassLate || 0} Trễ - ${s.sundayClassAbsentExcused || 0} VCP - ${s.sundayClassAbsentUnexcused || 0} VKP`;
            if (sm) sm.textContent = `${s.sundayMassLinedUp || 0} XH - ${s.sundayMassPresent || 0} Có - ${s.sundayMassLate || 0} Trễ - ${s.sundayMassAbsentExcused || 0} VCP - ${s.sundayMassAbsentUnexcused || 0} VKP`;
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
        const calc = calculateScore(st?.stats || {}, state.formula);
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

        const decimals = Number(state.formula?.roundingDecimals) === 1 ? 1 : 2;
        if (els.suggestedScoreValue) els.suggestedScoreValue.textContent = calc.suggestedScore.toFixed(decimals);
        if (els.clampBadge) {
            const clamped = calc.wasClampedToZero || calc.wasClampedToMax;
            els.clampBadge.classList.toggle('d-none', !clamped);
            els.clampBadge.textContent = calc.wasClampedToMax ? 'Trần 10.0 (không cộng dồn)' : 'Đã chặn âm (>= 0.0)';
        }
        if (els.thuGiftBadge) els.thuGiftBadge.classList.toggle('d-none', !calc.eligibleForThursdayGift);

        if (els.subScoresStrip) {
            els.subScoresStrip.classList.toggle('d-none', !calc.isParishStandard);
            if (calc.isParishStandard) {
                if (els.subClassScore) els.subClassScore.textContent = calc.classAttendanceScore !== null ? calc.classAttendanceScore.toFixed(2) : '--';
                if (els.subSunMassScore) els.subSunMassScore.textContent = calc.sundayMassIncluded && calc.sundayMassAttendanceScore !== null ? `${calc.sundayMassAttendanceScore.toFixed(2)} (${calc.effectiveSundayMassSessions}b)` : 'Miễn';
                if (els.subAvgBeforeBonus) els.subAvgBeforeBonus.textContent = calc.attendanceAverageBeforeBonus !== null ? calc.attendanceAverageBeforeBonus.toFixed(2) : '--';
                if (els.subThuBonusScore) els.subThuBonusScore.textContent = `+${Number(calc.thursdayBonusScore || 0).toFixed(2)}`;
            }
        }

        if (els.disciplineAlerts) {
            if (calc.disciplineAlerts && calc.disciplineAlerts.length > 0) {
                els.disciplineAlerts.innerHTML = calc.disciplineAlerts.map(a => `<div><i class="bi bi-exclamation-octagon-fill me-1"></i>${escapeHtml(a)}</div>`).join('');
                els.disciplineAlerts.classList.remove('d-none');
            } else {
                els.disciplineAlerts.classList.add('d-none');
            }
        }

        if (els.breakdownText) els.breakdownText.textContent = calc.breakdown;
        if (els.manualPanel?.classList.contains('d-none')) {
            populateManualInputs(calc);
        }

        const preview = computePreviewAverage(st, calc.suggestedScore);
        if (els.previewAvg) els.previewAvg.textContent = preview.avg !== null ? preview.avg.toFixed(2) : '---';
        if (els.previewRank) els.previewRank.textContent = preview.rank;
    }

    function populateManualInputs(source) {
        if (!source) return;
        const decimals = Number(state.formula?.roundingDecimals) === 1 ? 1 : 2;
        const includeSun = source.sundayMassIncluded !== false;
        const clsVal = source.classAttendanceScore;
        const sunVal = source.sundayMassAttendanceScore;
        const thuVal = source.thursdayBonusScore;
        const finalVal = source.finalDryRunScore !== undefined ? source.finalDryRunScore : source.suggestedScore;

        if (els.manualClassScoreInput) {
            els.manualClassScoreInput.value = clsVal !== null && clsVal !== undefined ? Number(clsVal).toFixed(2) : '';
        }
        if (els.manualSunMassScoreInput) {
            els.manualSunMassScoreInput.disabled = !includeSun;
            els.manualSunMassScoreInput.placeholder = includeSun ? '0.00' : 'Miễn';
            els.manualSunMassScoreInput.value = includeSun && sunVal !== null && sunVal !== undefined ? Number(sunVal).toFixed(2) : '';
        }
        if (els.manualThuBonusInput) {
            els.manualThuBonusInput.value = thuVal !== null && thuVal !== undefined ? Number(thuVal).toFixed(2) : '0.00';
        }
        if (els.manualScoreInput && finalVal !== null && finalVal !== undefined) {
            els.manualScoreInput.value = Number(finalVal).toFixed(decimals);
        }
    }

    function recalcManualFinalFromComponents() {
        if (!state.lastCalc) return;
        const includeSun = state.lastCalc.sundayMassIncluded !== false;
        const clsRaw = els.manualClassScoreInput?.value;
        const sunRaw = els.manualSunMassScoreInput?.value;
        const thuRaw = els.manualThuBonusInput?.value;

        const clsVal = clsRaw !== '' && clsRaw !== undefined ? clamp(Number(clsRaw), 0, 10) : null;
        const sunVal = includeSun && sunRaw !== '' && sunRaw !== undefined ? clamp(Number(sunRaw), 0, 10) : null;
        const thuVal = thuRaw !== '' && thuRaw !== undefined ? clamp(Number(thuRaw), 0, 5) : 0;

        let avgBefore = null;
        if (clsVal !== null && includeSun && sunVal !== null) {
            avgBefore = roundAwayFromZero((clsVal + sunVal) / 2.0, 2);
        } else if (clsVal !== null && !includeSun) {
            avgBefore = clsVal;
        } else if (clsVal !== null) {
            avgBefore = clsVal;
        } else if (includeSun && sunVal !== null) {
            avgBefore = sunVal;
        }

        if (avgBefore !== null && els.manualScoreInput) {
            const decimals = Number(state.formula?.roundingDecimals) === 1 ? 1 : 2;
            const computed = clamp(roundAwayFromZero(avgBefore + thuVal, decimals), 0, 10);
            els.manualScoreInput.value = computed.toFixed(decimals);

            const st = getSelectedStudent();
            const preview = computePreviewAverage(st, computed);
            if (els.previewAvg) els.previewAvg.textContent = preview.avg !== null ? preview.avg.toFixed(2) : '---';
            if (els.previewRank) els.previewRank.textContent = preview.rank;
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
                const subLine = item.classAttendanceScore !== null && item.classAttendanceScore !== undefined
                    ? `<div class="d-flex flex-wrap gap-1 mt-1" style="font-size: 0.72rem;">
                         <span class="badge bg-white text-dark border">Học: ${Number(item.classAttendanceScore).toFixed(2)}</span>
                         <span class="badge bg-white text-dark border">Lễ CN: ${item.sundayMassIncluded && item.sundayMassAttendanceScore !== null && item.sundayMassAttendanceScore !== undefined ? Number(item.sundayMassAttendanceScore).toFixed(2) : 'Miễn'}</span>
                         <span class="badge bg-success-subtle text-success-emphasis">+T5: ${Number(item.thursdayBonusScore || 0).toFixed(2)}</span>
                       </div>` : '';
                return `
                    <div class="border rounded-3 p-2 bg-light">
                        <div class="d-flex justify-content-between align-items-start gap-2">
                            <div>
                                <div class="fw-bold small">${idx + 1}. ${escapeHtml(item.fullName)}</div>
                                <div class="text-muted" style="font-size: 0.78rem;">${escapeHtml(item.studentCode)} • ${badge}</div>
                                ${subLine}
                                ${item.manualNote ? `<div class="text-secondary fst-italic" style="font-size: 0.75rem;">Lý do: ${escapeHtml(item.manualNote)}</div>` : ''}
                            </div>
                            <div class="text-end">
                                <div class="fw-bold text-primary">${Number(item.finalDryRunScore).toFixed(2)} đ</div>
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
            els.queueTableBody.innerHTML = '<tr><td colspan="9" class="text-center text-muted py-4">Chưa có học sinh nào trong danh sách Bước 5.</td></tr>';
            return;
        }

        els.queueTableBody.innerHTML = queue.map((item, idx) => {
            const tag = item.isManualOverride
                ? `<span class="badge bg-info-subtle text-info-emphasis ms-1" title="${escapeHtml(item.manualNote || '')}">Sửa tay</span>`
                : state.isDryRun
                    ? `<span class="badge bg-warning-subtle text-warning-emphasis ms-1">Dry-run</span>`
                    : `<span class="badge bg-success-subtle text-success-emphasis ms-1">Tự động</span>`;
            const noteLine = item.manualNote ? `<div class="text-muted fst-italic" style="font-size: 0.75rem;">${escapeHtml(item.manualNote)}</div>` : '';
            const classVal = item.classAttendanceScore !== null && item.classAttendanceScore !== undefined ? Number(item.classAttendanceScore).toFixed(2) : '--';
            const sunVal = item.sundayMassIncluded === false ? 'Miễn' : (item.sundayMassAttendanceScore !== null && item.sundayMassAttendanceScore !== undefined ? Number(item.sundayMassAttendanceScore).toFixed(2) : '--');
            const thuVal = Number(item.thursdayBonusScore || 0) > 0 ? `+${Number(item.thursdayBonusScore).toFixed(2)}` : '0.00';
            return `
                <tr>
                    <td class="text-center">${idx + 1}</td>
                    <td class="text-center fw-semibold text-primary">${escapeHtml(item.studentCode)}</td>
                    <td>${escapeHtml(item.fullName)}${noteLine}</td>
                    <td class="text-center">${classVal}</td>
                    <td class="text-center">${sunVal}</td>
                    <td class="text-center text-success fw-semibold">${thuVal}</td>
                    <td class="text-center fw-bold">${Number(item.finalDryRunScore).toFixed(2)}${tag}</td>
                    <td class="text-center fw-semibold text-primary">${item.tempSemesterAverage !== null && item.tempSemesterAverage !== undefined ? Number(item.tempSemesterAverage).toFixed(2) : '---'}</td>
                    <td class="text-center">
                        <button type="button" class="btn btn-sm btn-outline-primary py-0 px-2 me-1 asr-q-edit" data-sid="${item.studentId}">Sửa</button>
                        <button type="button" class="btn btn-sm btn-outline-danger py-0 px-2 asr-q-remove" data-sid="${item.studentId}">Xóa</button>
                    </td>
                </tr>`;
        }).join('');
    }

    async function loadStudents() {
        if (!state.fromDate || !state.toDate) return;
        const qs = new URLSearchParams({
            classId: String(state.classId),
            semester: String(state.semester),
            fromDate: state.fromDate,
            toDate: state.toDate,
            searchTerm: els.studentSearch ? els.studentSearch.value.trim() : '',
            onlyMissing: String(els.onlyMissingCheck ? els.onlyMissingCheck.checked : true),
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
                    if (!state.students.some(s => Number(s.studentId) === Number(state.selectedStudentId))) {
                        state.selectedStudentId = state.students[0].studentId;
                    }
                    els.studentSelect.innerHTML = state.students.map(s => {
                        const sel = Number(s.studentId) === Number(state.selectedStudentId) ? 'selected' : '';
                        const suffix = s.hasExistingDbScore ? ` [ĐÃ LƯU: ${Number(s.existingDbAttendanceScore).toFixed(2)}]` : s.isInReviewQueue ? ' [ĐANG Ở BƯỚC 5]' : '';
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
        const qs = new URLSearchParams({ classId: String(state.classId), semester: String(state.semester) });
        if (requestedDryRun !== null) qs.set('dryRun', String(requestedDryRun));

        try {
            const res = await apiGet(`/Grades/GetAttendanceReviewInit?${qs.toString()}`);
            const d = res.data;

            state.academicYearId = d.academicYearId;
            state.isAdmin = d.isAdmin;
            state.canManageSample = !!d.canManageParishSample;
            state.isLocked = d.isGradeLocked;
            state.canSaveRealToDb = d.canSaveRealToDb;
            state.isDryRun = d.isDryRun;
            state.hasAttendanceColumnInDb = d.hasAttendanceColumnInDb;
            state.attendanceColumnWeight = d.attendanceColumnWeight || 2;
            state.isAssumedWeight = d.isAssumedWeight;
            state.fromDate = d.fromDate;
            state.toDate = d.toDate;
            state.formula = d.formula;
            state.formulaSource = d.formulaSource || null;
            state.reviewQueue = d.reviewQueue || [];

            if (els.fromDate) els.fromDate.value = state.fromDate;
            if (els.toDate) els.toDate.value = state.toDate;
            if (els.noWindowWarn) els.noWindowWarn.classList.toggle('d-none', !!d.hasSavedTimeWindow);

            updateModeUi();
            renderFormulaEditor();
            renderReviewQueue();

            if (d.requiresWeightSetup && els.weightModalEl) {
                if (els.precheckDryRunNote) els.precheckDryRunNote.classList.toggle('d-none', !state.isDryRun);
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
        let breakdown = state.lastCalc.breakdown;
        let classScore = state.lastCalc.classAttendanceScore;
        let sunMassScore = state.lastCalc.sundayMassAttendanceScore;
        let avgBeforeBonus = state.lastCalc.attendanceAverageBeforeBonus;
        let thuBonus = state.lastCalc.thursdayBonusScore || 0;
        const includeSun = state.lastCalc.sundayMassIncluded !== false;

        if (isManual) {
            const clsRaw = els.manualClassScoreInput?.value;
            const sunRaw = els.manualSunMassScoreInput?.value;
            const thuRaw = els.manualThuBonusInput?.value;

            if (clsRaw !== '' && clsRaw !== undefined) {
                classScore = Number(clsRaw);
                if (isNaN(classScore) || classScore < 0 || classScore > 10) {
                    showAlert('Điểm CC Đi học bắt buộc nằm trong khoảng [0.0, 10.0].', 'danger');
                    return;
                }
            }
            if (includeSun && sunRaw !== '' && sunRaw !== undefined) {
                sunMassScore = Number(sunRaw);
                if (isNaN(sunMassScore) || sunMassScore < 0 || sunMassScore > 10) {
                    showAlert('Điểm CC Đi lễ CN bắt buộc nằm trong khoảng [0.0, 10.0].', 'danger');
                    return;
                }
            } else if (!includeSun) {
                sunMassScore = null;
            }
            if (thuRaw !== '' && thuRaw !== undefined) {
                thuBonus = Number(thuRaw);
                if (isNaN(thuBonus) || thuBonus < 0 || thuBonus > 5) {
                    showAlert('Điểm cộng Lễ Thứ 5 bắt buộc nằm trong khoảng [0.0, 5.0].', 'danger');
                    return;
                }
            } else {
                thuBonus = 0;
            }

            finalScore = Number(els.manualScoreInput?.value);
            manualNote = (els.manualNoteInput?.value || '').trim();
            if (isNaN(finalScore) || finalScore < 0 || finalScore > 10) {
                showAlert('Điểm Chuyên cần chốt bắt buộc nằm trong khoảng [0.0, 10.0].', 'danger');
                return;
            }
            if (!manualNote) {
                showAlert('Vui lòng nhập ghi chú lý do ngoại lệ khi điều chỉnh tay.', 'warning');
                return;
            }

            if (classScore !== null && classScore !== undefined && includeSun && sunMassScore !== null && sunMassScore !== undefined) {
                avgBeforeBonus = roundAwayFromZero((classScore + sunMassScore) / 2.0, 2);
            } else if (classScore !== null && classScore !== undefined) {
                avgBeforeBonus = roundAwayFromZero(classScore, 2);
            }

            const decimals = Number(state.formula?.roundingDecimals) === 1 ? 1 : 2;
            const clsTxt = classScore !== null && classScore !== undefined ? classScore.toFixed(2) : '--';
            const sunTxt = includeSun ? (sunMassScore !== null && sunMassScore !== undefined ? sunMassScore.toFixed(2) : '--') : 'Miễn';
            const avgTxt = avgBeforeBonus !== null && avgBeforeBonus !== undefined ? avgBeforeBonus.toFixed(2) : '--';
            breakdown = `[Sửa tay] CC Đi học: ${clsTxt} | CC Lễ CN: ${sunTxt} => TB: ${avgTxt} | Cộng Lễ T5: +${thuBonus.toFixed(2)} => Chuyên cần: ${finalScore.toFixed(decimals)}/10`;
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
                breakdown: breakdown,
                attendanceColumnWeight: state.attendanceColumnWeight || 2,
                isAssumedWeight: state.isAssumedWeight,
                classAttendanceScore: classScore,
                sundayMassAttendanceScore: sunMassScore,
                attendanceAverageBeforeBonus: avgBeforeBonus,
                thursdayBonusScore: thuBonus,
                sundayMassIncluded: includeSun,
                unexcusedRemindedOnTime: !!st.stats?.sundayClassUnexcusedRemindedOnTime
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
        bindParishRuleEditorEvents();
        bindLegacyFormulaEditorEvents();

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

        els.formulaModeSelect?.addEventListener('change', () => {
            if (!state.formula) return;
            state.formula.formulaMode = els.formulaModeSelect.value;
            if (state.formula.formulaMode === 'PARISH_STANDARD' && !state.formula.parishRule) {
                state.formula.parishRule = createDefaultParishRule(!state.formulaSource?.isSundayMassExemptDefault);
            } else if (state.formula.formulaMode === 'HYBRID_LEGACY' && (!state.formula.criteria || state.formula.criteria.length === 0)) {
                state.formula.criteria = [
                    { id: 'thursday_mass', label: 'Đi lễ Thứ 5', enabled: true, perSessionRules: [{ enabled: true, targetStatus: 'PRESENT', operation: 'ADD', pointsPerSession: 0.25 }], conditionalRules: { enabled: false, targetStatus: 'PRESENT', matchMode: 'BEST_SINGLE_MATCH', conditions: [] } },
                    { id: 'sunday_class', label: 'Học Giáo lý Chúa Nhật', enabled: true, perSessionRules: [{ enabled: true, targetStatus: 'ABSENT_UNEXCUSED', operation: 'SUBTRACT', pointsPerSession: 0.5 }], conditionalRules: { enabled: false, targetStatus: 'ABSENT_UNEXCUSED', matchMode: 'BEST_SINGLE_MATCH', conditions: [] } },
                    { id: 'sunday_mass', label: 'Đi lễ Chúa Nhật', enabled: true, perSessionRules: [{ enabled: true, targetStatus: 'ABSENT_UNEXCUSED', operation: 'SUBTRACT', pointsPerSession: 0.5 }], conditionalRules: { enabled: false, targetStatus: 'PRESENT', matchMode: 'BEST_SINGLE_MATCH', conditions: [] } }
                ];
            }
            renderFormulaEditor();
        });

        els.btnViewSamplePdf?.addEventListener('click', () => {
            const url = state.formulaSource?.referencePdfUrl;
            if (!url || !els.pdfModalEl) return;
            if (els.pdfModalTitle) els.pdfModalTitle.textContent = state.formulaSource.referencePdfFileName || 'PDF Quy định tính điểm mẫu';
            if (els.pdfIframe) els.pdfIframe.src = url;
            if (els.pdfOpenTabLink) els.pdfOpenTabLink.href = url;
            if (els.pdfDownloadLink) els.pdfDownloadLink.href = `${url}?download=true`;
            bootstrap.Modal.getOrCreateInstance(els.pdfModalEl).show();
        });

        els.pdfModalEl?.addEventListener('hidden.bs.modal', () => {
            if (els.pdfIframe) els.pdfIframe.src = '';
        });

        els.btnOpenParishSampleAdmin?.addEventListener('click', () => {
            if (!els.adminSampleModalEl) return;
            updateFormulaSourceUi();
            if (els.samplePdfInput) els.samplePdfInput.value = '';
            bootstrap.Modal.getOrCreateInstance(els.adminSampleModalEl).show();
        });

        els.btnSaveParishSample?.addEventListener('click', async () => {
            if (!state.formula) return;
            const fd = new FormData();
            fd.append('Semester', String(state.semester));
            fd.append('FormulaJson', JSON.stringify(state.formula));
            if (els.samplePdfInput?.files?.[0]) {
                fd.append('ReferencePdfFile', els.samplePdfInput.files[0]);
            }
            try {
                els.btnSaveParishSample.disabled = true;
                const res = await fetch('/Grades/SaveParishAttendanceSample', {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'X-CSRF-TOKEN': getCsrfToken() },
                    body: fd
                });
                const json = await res.json().catch(() => ({ success: false, message: 'Phản hồi không hợp lệ.' }));
                if (!res.ok || !json.success) throw new Error(json.message || `Lỗi ${res.status}`);
                bootstrap.Modal.getOrCreateInstance(els.adminSampleModalEl).hide();
                showAlert(json.message, 'success');
                await loadInitialState(state.isDryRun);
            } catch (err) {
                showAlert(err.message, 'danger');
            } finally {
                els.btnSaveParishSample.disabled = false;
            }
        });

        els.btnResetToSample?.addEventListener('click', async () => {
            if (!window.confirm('Khôi phục công thức của lớp này về Mẫu chuẩn toàn Giáo xứ? Bản tùy chỉnh riêng của lớp sẽ bị xóa.')) return;
            try {
                const res = await apiPost('/Grades/ResetClassFormulaToSample', {
                    classId: state.classId,
                    semester: state.semester
                });
                state.formula = res.data.formula;
                state.formulaSource = res.data.formulaSource;
                updateFormulaSourceUi();
                renderFormulaEditor();
                showAlert(res.message, 'success');
                await loadStudents();
            } catch (err) {
                showAlert(err.message, 'danger');
            }
        });

        els.remindedCheck?.addEventListener('change', () => {
            const st = getSelectedStudent();
            if (!st || !st.stats) return;
            st.stats.sundayClassUnexcusedRemindedOnTime = els.remindedCheck.checked;
            recalculateCurrentStudent();
        });

        els.btnConfirmWeight?.addEventListener('click', async () => {
            const chosen = document.querySelector('input[name="asrPrecheckWeight"]:checked')?.value || '2';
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
                await loadInitialState(state.isDryRun);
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
            state.formula.baseScore = clamp(Number(els.baseScore.value || 0), 0, 10);
            recalculateCurrentStudent();
        });

        els.roundingDecimals?.addEventListener('change', () => {
            if (!state.formula) return;
            state.formula.roundingDecimals = parseInt(els.roundingDecimals.value, 10) === 1 ? 1 : 2;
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
            if (!els.manualPanel.classList.contains('d-none')) {
                const st = getSelectedStudent();
                const queued = st ? state.reviewQueue.find(q => Number(q.studentId) === Number(st.studentId)) : null;
                if (queued && queued.isManualOverride) {
                    populateManualInputs(queued);
                    if (els.manualNoteInput) els.manualNoteInput.value = queued.manualNote || '';
                } else if (st && st.hasExistingDbScore && st.existingDbClassScore !== null && st.existingDbClassScore !== undefined) {
                    populateManualInputs({
                        classAttendanceScore: st.existingDbClassScore,
                        sundayMassAttendanceScore: st.existingDbSundayMassScore,
                        thursdayBonusScore: st.existingDbThursdayBonusScore,
                        suggestedScore: st.existingDbAttendanceScore,
                        sundayMassIncluded: state.lastCalc ? state.lastCalc.sundayMassIncluded : true
                    });
                    if (els.manualNoteInput) els.manualNoteInput.value = st.existingDbManualNote || '';
                } else {
                    populateManualInputs(state.lastCalc);
                }
            }
        });
        [els.manualClassScoreInput, els.manualSunMassScoreInput, els.manualThuBonusInput].forEach(inp => {
            inp?.addEventListener('input', recalcManualFinalFromComponents);
        });
        els.manualScoreInput?.addEventListener('input', () => {
            const st = getSelectedStudent();
            const val = Number(els.manualScoreInput.value);
            if (!isNaN(val) && val >= 0 && val <= 10) {
                const preview = computePreviewAverage(st, val);
                if (els.previewAvg) els.previewAvg.textContent = preview.avg !== null ? preview.avg.toFixed(2) : '---';
                if (els.previewRank) els.previewRank.textContent = preview.rank;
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
                    attendanceColumnWeight: state.attendanceColumnWeight || 2,
                    isAssumedWeight: state.isAssumedWeight
                });
                (res.data || []).forEach(item => {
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
                        classId: state.classId, semester: state.semester, studentId: sid, isDryRun: state.isDryRun
                    });
                    state.reviewQueue = state.reviewQueue.filter(x => Number(x.studentId) !== sid);
                    renderReviewQueue();
                    showAlert(res.message, 'info');
                    await loadStudents();
                } catch (err) {
                    showAlert(err.message, 'danger');
                }
            } else if (btn.classList.contains('asr-q-edit')) {
                if (els.onlyMissingCheck && els.onlyMissingCheck.checked) els.onlyMissingCheck.checked = false;
                state.selectedStudentId = sid;
                await loadStudents();
                const existingItem = state.reviewQueue.find(x => Number(x.studentId) === sid);
                if (existingItem && existingItem.isManualOverride && els.manualPanel) {
                    els.manualPanel.classList.remove('d-none');
                    populateManualInputs(existingItem);
                    if (els.manualNoteInput) els.manualNoteInput.value = existingItem.manualNote || '';
                }
                els.studentSelect?.scrollIntoView({ behavior: 'smooth', block: 'center' });
            }
        };

        els.queueTableBody?.addEventListener('click', queueClickHandler);
        els.queueMobileList?.addEventListener('click', queueClickHandler);

        els.btnCommitDb?.addEventListener('click', async () => {
            if (state.reviewQueue.length === 0) return;
            if (!window.confirm(`Xác nhận chốt lưu chính thức điểm Chuyên cần cho ${state.reviewQueue.length} học sinh vào Sổ điểm Học kỳ ${state.semester}?`)) return;
            try {
                els.btnCommitDb.disabled = true;
                const res = await apiPost('/Grades/SaveAttendanceScoresToGradebook', {
                    classId: state.classId, semester: state.semester, fromDryRun: state.isDryRun, formulaSnapshot: state.formula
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
            if (!window.confirm('Kết thúc phiên Dry-run và xóa sạch toàn bộ dữ liệu tạm trên Redis (KHÔNG lưu vào Database)?')) return;
            try {
                const res = await apiPost('/Grades/EndAttendanceDryRun', { classId: state.classId, semester: state.semester });
                state.reviewQueue = [];
                if (state.canSaveRealToDb) state.isDryRun = false;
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
