(function () {
    let currentSacramentTimeline = [];
    let canEditCurrentSacrament = false;

    function getSacCsrfToken() {
        return document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
    }

    function escapeSacHtml(value) {
        if (value === null || value === undefined) return '';
        return String(value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function getLocalTodayIsoDate() {
        const now = new Date();
        const year = now.getFullYear();
        const month = String(now.getMonth() + 1).padStart(2, '0');
        const day = String(now.getDate()).padStart(2, '0');
        return `${year}-${month}-${day}`;
    }

    function formatCertFileSize(bytes) {
        if (!bytes || bytes <= 0) return '0 KB';
        if (bytes < 1024) return bytes + ' B';
        if (bytes < 1024 * 1024) return Math.round(bytes / 1024) + ' KB';
        return (bytes / (1024 * 1024)).toFixed(1) + ' MB';
    }

    function showSacramentAlert(message, isSuccess) {
        const box = document.getElementById('sacActionAlert');
        box.className = `alert alert-${isSuccess ? 'success' : 'danger'} border-0 shadow-sm small py-2 mb-3`;
        box.textContent = message;
        box.classList.remove('d-none');
    }

    function selectSacramentStepForEdit(sacramentType) {
        document.getElementById('sacInputType').value = sacramentType;
        const item = currentSacramentTimeline.find(x => x.sacramentType === sacramentType);

        if (item && item.isCompleted) {
            document.getElementById('sacInputRecordId').value = item.id || 0;
            document.getElementById('sacInputDate').value = item.receivedDate || '';
            document.getElementById('sacInputParish').value = (item.parishName && !item.parishName.includes('Kế thừa')) ? item.parishName : 'Giáo xứ Phú Trung';
            document.getElementById('sacInputPriest').value = item.priestName || '';
            document.getElementById('sacInputGodparent').value = item.godparentName || '';
            document.getElementById('sacInputBookNo').value = item.registryBookNumber || '';
            document.getElementById('sacInputNotes').value = (item.notes && !item.notes.includes('Chưa cập nhật Số sổ bộ')) ? item.notes : '';
        } else {
            document.getElementById('sacInputRecordId').value = 0;
            document.getElementById('sacInputDate').value = getLocalTodayIsoDate();
            document.getElementById('sacInputParish').value = 'Giáo xứ Phú Trung';
            document.getElementById('sacInputPriest').value = '';
            document.getElementById('sacInputGodparent').value = '';
            document.getElementById('sacInputBookNo').value = '';
            document.getElementById('sacInputNotes').value = '';
        }
    }

    async function loadSacramentTimeline(studentId, selectStepType) {
        const loadingEl = document.getElementById('sacTimelineLoading');
        const containerEl = document.getElementById('sacTimelineContainer');
        const alertBox = document.getElementById('sacMissingAlertsBox');

        loadingEl.classList.remove('d-none');
        containerEl.innerHTML = '';
        alertBox.classList.add('d-none');
        alertBox.innerHTML = '';

        try {
            const res = await fetch(`/Sacraments/GetRecords/${studentId}`);
            if (!res.ok) throw new Error(`HTTP ${res.status}`);
            const data = await res.json();
            loadingEl.classList.add('d-none');

            if (!data.success) {
                containerEl.innerHTML = `<div class="alert alert-danger small">${escapeSacHtml(data.message || 'Không thể tải dữ liệu Bí tích.')}</div>`;
                return;
            }

            document.getElementById('sacStudentTitle').textContent = `${data.christianName} ${data.fullName}`;
            document.getElementById('sacStudentSubTitle').textContent = `Mã QR: ${data.studentCode} | Ngày sinh: ${data.dateOfBirthDisplay} (${data.currentAge} tuổi)`;

            currentSacramentTimeline = data.timeline || [];
            canEditCurrentSacrament = data.canEdit === true;

            document.getElementById('sacFormCard').style.opacity = canEditCurrentSacrament ? '1' : '0.6';
            document.getElementById('btnSaveSacrament').disabled = !canEditCurrentSacrament;

            if (data.missingAlerts && data.missingAlerts.length > 0) {
                const ul = document.createElement('ul');
                ul.className = 'mb-0 ps-3 small';
                data.missingAlerts.forEach(a => {
                    const li = document.createElement('li');
                    li.textContent = a.warningMessage;
                    ul.appendChild(li);
                });

                alertBox.className = 'alert alert-warning border-0 shadow-sm mb-3 py-2';
                alertBox.innerHTML = '<div class="fw-bold small mb-1"><i class="bi bi-exclamation-triangle-fill me-1"></i>Cảnh báo độ tuổi lãnh nhận Bí tích:</div>';
                alertBox.appendChild(ul);
                alertBox.classList.remove('d-none');
            }

            currentSacramentTimeline.forEach(item => {
                const stepDiv = document.createElement('div');
                stepDiv.className = `sacrament-step ${item.isCompleted ? 'completed' : 'pending'}`;

                const dotSpan = document.createElement('span');
                dotSpan.className = `sacrament-dot ${item.isCompleted ? 'done' : 'todo'}`;
                dotSpan.innerHTML = item.isCompleted ? '<i class="bi bi-check-lg"></i>' : escapeSacHtml(item.sacramentType);
                stepDiv.appendChild(dotSpan);

                const headerDiv = document.createElement('div');
                headerDiv.className = 'd-flex justify-content-between align-items-center mb-1';

                const titleStrong = document.createElement('strong');
                titleStrong.className = item.isCompleted ? 'text-success' : 'text-secondary';
                titleStrong.textContent = `${item.sacramentType}. ${item.sacramentName}`;
                headerDiv.appendChild(titleStrong);

                const actionGroup = document.createElement('div');
                actionGroup.className = 'd-flex gap-1';

                if (canEditCurrentSacrament) {
                    const editBtn = document.createElement('button');
                    editBtn.type = 'button';
                    editBtn.className = 'btn btn-outline-primary btn-sm py-0 px-2 rounded-pill';
                    editBtn.style.fontSize = '0.75rem';
                    editBtn.innerHTML = '<i class="bi bi-pencil-square me-1"></i>' + (item.isCompleted ? 'Sửa sổ bộ' : 'Ghi sổ bộ');
                    editBtn.onclick = () => selectSacramentStepForEdit(item.sacramentType);
                    actionGroup.appendChild(editBtn);

                    if (item.isCompleted && item.id > 0) {
                        const delBtn = document.createElement('button');
                        delBtn.type = 'button';
                        delBtn.className = 'btn btn-outline-danger btn-sm py-0 px-2 rounded-pill';
                        delBtn.style.fontSize = '0.75rem';
                        delBtn.innerHTML = '<i class="bi bi-trash"></i>';
                        delBtn.title = 'Xóa bản ghi này';
                        delBtn.onclick = () => submitDeleteSacramentRecord(item.id, data.studentId);
                        actionGroup.appendChild(delBtn);
                    }
                }

                headerDiv.appendChild(actionGroup);
                stepDiv.appendChild(headerDiv);

                if (item.isCompleted) {
                    const detailDiv = document.createElement('div');
                    detailDiv.className = 'small text-dark mt-1';

                    const line1 = document.createElement('div');
                    line1.innerHTML = `<i class="bi bi-calendar-check text-success me-1"></i>Ngày nhận: <strong>${escapeSacHtml(item.receivedDateDisplay || '--')}</strong> | Nơi nhận: <strong>${escapeSacHtml(item.parishName || 'Giáo xứ Phú Trung')}</strong>`;
                    detailDiv.appendChild(line1);

                    const line2 = document.createElement('div');
                    line2.className = 'text-muted mt-1';
                    line2.textContent = `Số Sổ bộ: ${item.registryBookNumber || 'Chưa ghi'} | Linh mục: ${item.priestName || 'Chưa ghi'} | Người đỡ đầu: ${item.godparentName || 'Chưa ghi'}`;
                    detailDiv.appendChild(line2);

                    if (item.notes) {
                        const noteDiv = document.createElement('div');
                        noteDiv.className = 'fst-italic text-secondary mt-1';
                        noteDiv.textContent = `Ghi chú: ${item.notes}`;
                        detailDiv.appendChild(noteDiv);
                    }

                    const certs = Array.isArray(item.certificates) ? item.certificates : [];
                    const certSection = document.createElement('div');
                    certSection.className = 'mt-2 pt-2 border-top d-flex flex-wrap align-items-center justify-content-between gap-2';

                    const certListWrap = document.createElement('div');
                    certListWrap.className = 'd-flex flex-wrap align-items-center gap-1';

                    if (certs.length > 0) {
                        certs.forEach(cert => {
                            const chip = document.createElement('div');
                            chip.className = 'd-inline-flex align-items-center gap-1 bg-white border rounded-pill px-2 py-1 shadow-sm';
                            chip.style.fontSize = '0.76rem';

                            const isPdf = (cert.contentType || '').toLowerCase().includes('pdf') ||
                                (cert.originalFileName || '').toLowerCase().endsWith('.pdf');

                            const link = document.createElement('a');
                            link.href = `/CloudMedia/File/${cert.id}`;
                            link.target = '_blank';
                            link.rel = 'noopener noreferrer';
                            link.className = 'text-decoration-none text-dark fw-semibold d-inline-flex align-items-center gap-1';

                            const icon = document.createElement('i');
                            icon.className = isPdf ? 'bi bi-file-earmark-pdf-fill text-danger' : 'bi bi-file-earmark-image-fill text-primary';
                            link.appendChild(icon);

                            const nameSpan = document.createElement('span');
                            nameSpan.textContent = cert.originalFileName || `ChungNhan_${cert.id}`;
                            link.appendChild(nameSpan);

                            const sizeSpan = document.createElement('span');
                            sizeSpan.className = 'text-muted fw-normal';
                            sizeSpan.textContent = `(${formatCertFileSize(cert.fileSize)})`;
                            link.appendChild(sizeSpan);

                            chip.appendChild(link);

                            if (canEditCurrentSacrament) {
                                const delCertBtn = document.createElement('button');
                                delCertBtn.type = 'button';
                                delCertBtn.className = 'btn btn-link text-danger p-0 ms-1 lh-1';
                                delCertBtn.title = 'Xóa chứng nhận';
                                delCertBtn.innerHTML = '<i class="bi bi-x-circle-fill"></i>';
                                delCertBtn.onclick = () => submitDeleteCertificate(cert.id, data.studentId, item.sacramentType);
                                chip.appendChild(delCertBtn);
                            }

                            certListWrap.appendChild(chip);
                        });
                    } else {
                        const emptyCert = document.createElement('span');
                        emptyCert.className = 'text-muted fst-italic';
                        emptyCert.style.fontSize = '0.76rem';
                        emptyCert.textContent = 'Chưa có chứng nhận đính kèm.';
                        certListWrap.appendChild(emptyCert);
                    }

                    certSection.appendChild(certListWrap);

                    if (canEditCurrentSacrament) {
                        if (item.id > 0) {
                            const uploadWrap = document.createElement('div');
                            uploadWrap.className = 'd-inline-flex align-items-center';

                            const fileInput = document.createElement('input');
                            fileInput.type = 'file';
                            fileInput.className = 'd-none';
                            fileInput.accept = '.pdf,.jpg,.jpeg,.png,.webp';
                            fileInput.onchange = () => submitUploadCertificate(item.id, data.studentId, item.sacramentType, fileInput);

                            const uploadBtn = document.createElement('button');
                            uploadBtn.type = 'button';
                            uploadBtn.className = 'btn btn-outline-success btn-sm rounded-pill py-0 px-2';
                            uploadBtn.style.fontSize = '0.75rem';
                            uploadBtn.innerHTML = '<i class="bi bi-cloud-arrow-up me-1"></i>Tải chứng nhận';
                            uploadBtn.onclick = () => fileInput.click();

                            uploadWrap.appendChild(fileInput);
                            uploadWrap.appendChild(uploadBtn);
                            certSection.appendChild(uploadWrap);
                        } else {
                            const saveFirstHint = document.createElement('button');
                            saveFirstHint.type = 'button';
                            saveFirstHint.className = 'btn btn-outline-secondary btn-sm rounded-pill py-0 px-2';
                            saveFirstHint.style.fontSize = '0.72rem';
                            saveFirstHint.textContent = 'Lưu sổ bộ trước để đính kèm';
                            saveFirstHint.onclick = () => selectSacramentStepForEdit(item.sacramentType);
                            certSection.appendChild(saveFirstHint);
                        }
                    }

                    detailDiv.appendChild(certSection);
                    stepDiv.appendChild(detailDiv);
                } else {
                    const emptyDiv = document.createElement('div');
                    emptyDiv.className = 'small text-muted fst-italic';
                    emptyDiv.textContent = 'Chưa có dữ liệu lãnh nhận Bí tích này.';
                    stepDiv.appendChild(emptyDiv);
                }

                containerEl.appendChild(stepDiv);
            });

            const targetStep = (selectStepType && selectStepType >= 1 && selectStepType <= 4) ? selectStepType : 1;
            selectSacramentStepForEdit(targetStep);
        } catch (err) {
            loadingEl.classList.add('d-none');
            containerEl.innerHTML = `<div class="alert alert-danger small">Lỗi tải Sổ bộ Bí tích: ${escapeSacHtml(err?.message || 'Không xác định')}</div>`;
        }
    }

    async function submitSaveSacramentRecord() {
        const studentId = parseInt(document.getElementById('sacInputStudentId').value);
        const recordId = parseInt(document.getElementById('sacInputRecordId').value) || 0;
        const sacType = parseInt(document.getElementById('sacInputType').value);
        const receivedDate = document.getElementById('sacInputDate').value;
        const parishName = document.getElementById('sacInputParish').value.trim();
        const priestName = document.getElementById('sacInputPriest').value.trim();
        const godparentName = document.getElementById('sacInputGodparent').value.trim();
        const bookNo = document.getElementById('sacInputBookNo').value.trim();
        const notes = document.getElementById('sacInputNotes').value.trim();

        if (!studentId || studentId <= 0) {
            showSacramentAlert('Không xác định được hồ sơ thiếu nhi cần lưu!', false);
            return;
        }
        if (!receivedDate || !parishName) {
            showSacramentAlert('Vui lòng nhập đầy đủ Ngày lãnh nhận và Tên Giáo xứ ban Bí tích!', false);
            return;
        }

        const token = getSacCsrfToken();
        try {
            const res = await fetch('/Sacraments/SaveRecord', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'X-CSRF-TOKEN': token,
                    'RequestVerificationToken': token
                },
                body: JSON.stringify({
                    id: recordId > 0 ? recordId : null,
                    studentId: studentId,
                    sacramentType: sacType,
                    receivedDate: receivedDate,
                    parishName: parishName,
                    priestName: priestName,
                    godparentName: godparentName,
                    registryBookNumber: bookNo,
                    notes: notes
                })
            });

            const rawText = await res.text();
            let result = null;
            try { result = rawText ? JSON.parse(rawText) : null; } catch { result = null; }

            if (res.ok && result && result.success) {
                showSacramentAlert(result.message, true);
                await loadSacramentTimeline(studentId, sacType);
            } else {
                showSacramentAlert(result?.message || `Không thể lưu thông tin Bí tích (HTTP ${res.status}).`, false);
            }
        } catch (err) {
            showSacramentAlert('Lỗi kết nối máy chủ: ' + err.message, false);
        }
    }

    async function submitDeleteSacramentRecord(recordId, studentId) {
        if (!confirm('Bạn có chắc chắn muốn xóa bản ghi Bí tích này khỏi Sổ bộ?')) return;
        try {
            const res = await fetch('/Sacraments/DeleteRecord', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'X-CSRF-TOKEN': getSacCsrfToken()
                },
                body: JSON.stringify({ recordId: recordId, studentId: studentId })
            });

            const result = await res.json();
            if (result.success) {
                showSacramentAlert(result.message, true);
                await loadSacramentTimeline(studentId, 1);
            } else {
                showSacramentAlert(result.message || 'Không thể xóa bản ghi.', false);
            }
        } catch (err) {
            showSacramentAlert('Lỗi kết nối máy chủ: ' + err.message, false);
        }
    }

    async function submitUploadCertificate(recordId, studentId, sacramentType, fileInput) {
        const file = fileInput?.files?.[0];
        if (!file) return;

        const allowedExts = ['.pdf', '.jpg', '.jpeg', '.png', '.webp'];
        const lowerName = (file.name || '').toLowerCase();
        if (!allowedExts.some(ext => lowerName.endsWith(ext))) {
            showSacramentAlert('Định dạng chứng nhận không hợp lệ. Chỉ chấp nhận .pdf, .jpg, .jpeg, .png, .webp.', false);
            fileInput.value = '';
            return;
        }
        if (file.size > 10 * 1024 * 1024) {
            showSacramentAlert('Dung lượng tệp chứng nhận vượt quá giới hạn tối đa 10 MB.', false);
            fileInput.value = '';
            return;
        }

        const formData = new FormData();
        formData.append('recordId', recordId.toString());
        formData.append('certificateFile', file);

        try {
            const res = await fetch('/Sacraments/UploadCertificate', {
                method: 'POST',
                headers: { 'X-CSRF-TOKEN': getSacCsrfToken() },
                body: formData
            });

            const rawText = await res.text();
            let result = null;
            try { result = rawText ? JSON.parse(rawText) : null; } catch { result = null; }

            if (res.ok && result && result.success) {
                showSacramentAlert(result.message || 'Đã tải lên chứng nhận Bí tích thành công!', true);
                await loadSacramentTimeline(studentId, sacramentType);
            } else {
                showSacramentAlert(result?.message || `Không thể tải lên chứng nhận (HTTP ${res.status}).`, false);
            }
        } catch (err) {
            showSacramentAlert('Lỗi kết nối khi tải chứng nhận: ' + err.message, false);
        } finally {
            fileInput.value = '';
        }
    }

    async function submitDeleteCertificate(cloudMediaFileId, studentId, sacramentType) {
        if (!confirm('Bạn có chắc chắn muốn xóa tệp chứng nhận Bí tích này?')) return;

        const formData = new FormData();
        formData.append('cloudMediaFileId', cloudMediaFileId.toString());

        try {
            const res = await fetch('/Sacraments/DeleteCertificate', {
                method: 'POST',
                headers: { 'X-CSRF-TOKEN': getSacCsrfToken() },
                body: formData
            });

            const rawText = await res.text();
            let result = null;
            try { result = rawText ? JSON.parse(rawText) : null; } catch { result = null; }

            if (res.ok && result && result.success) {
                showSacramentAlert(result.message || 'Đã xóa chứng nhận Bí tích!', true);
                await loadSacramentTimeline(studentId, sacramentType);
            } else {
                showSacramentAlert(result?.message || `Không thể xóa chứng nhận (HTTP ${res.status}).`, false);
            }
        } catch (err) {
            showSacramentAlert('Lỗi kết nối khi xóa chứng nhận: ' + err.message, false);
        }
    }

    window.openSacramentModal = async function (studentId) {
        document.getElementById('sacInputStudentId').value = studentId;
        document.getElementById('sacActionAlert').classList.add('d-none');
        const modalEl = document.getElementById('sacramentRegistryModal');
        bootstrap.Modal.getOrCreateInstance(modalEl).show();
        await loadSacramentTimeline(studentId, 1);
    };
    window.onSacramentTypeSelectChange = function () {
        selectSacramentStepForEdit(parseInt(document.getElementById('sacInputType').value));
    };
    window.selectSacramentStepForEdit = selectSacramentStepForEdit;
    window.submitSaveSacramentRecord = submitSaveSacramentRecord;
    window.submitDeleteSacramentRecord = submitDeleteSacramentRecord;
})();
