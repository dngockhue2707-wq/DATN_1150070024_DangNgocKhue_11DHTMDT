
"use strict";

document.addEventListener("staff-auth-ready", () => {
    const s = window.Staff;

    let bookings = [];
    let keyword = "";
    let filter = "Tất cả";
    let csrfToken = "";

    const create = (tag, className = "", value = "") => {
        const node = document.createElement(tag);
        node.className = className;
        node.textContent = String(value ?? "");
        return node;
    };

    async function api(url, options = {}) {
        const response = await fetch(url, {
            credentials: "same-origin",
            ...options
        });

        if (response.status === 401) {
            window.location.href = "/login.html";
            throw new Error("Vui lòng đăng nhập lại.");
        }

        const data = await response.json().catch(() => ({}));

        if (!response.ok) {
            throw new Error(
                data.message || `Yêu cầu thất bại (${response.status}).`
            );
        }

        return data;
    }

    async function getCsrfToken() {
        if (csrfToken) return csrfToken;

        const data = await api("/api/account/csrf-token");
        csrfToken = data.csrfToken;

        return csrfToken;
    }

    async function postCheckIn(id, cccd = null, choPhepNhanSom = false) {
        const token = await getCsrfToken();

        return api(`/api/staff/bookings/${id}/check-in`, {
            method: "POST",
            headers: {
                "Content-Type": "application/json",
                "X-CSRF-TOKEN": token
            },
            body: JSON.stringify({
                CCCD: cccd,
                ChoPhepNhanSom: choPhepNhanSom
            })
        });
    }

    const badge = status => {
        const types = {
            "Đã xác nhận": "confirmed",
            "Đã đặt cọc": "deposit",
            "Đã nhận phòng": "occupied",
            "No-show": "noshow"
        };

        return create(
            "span",
            "sc-status " + (types[status] || "neutral"),
            status === "No-show"
                ? "Khách không đến"
                : status
        );
    };

    const card = (label, value, symbol, type) => {
        const node = create("article", "sc-stat");

        node.appendChild(
            create("span", "sc-stat-icon " + type, symbol)
        );

        const body = create("div");

        body.append(
            create("strong", "", value),
            create("small", "", label)
        );

        node.appendChild(body);

        return node;
    };

    function createCheckInDialog() {
        const style = document.createElement("style");

        style.textContent = `
            .sc-identity-dialog {
                width: min(460px, calc(100% - 32px));
                border: none;
                padding: 0;
                border-radius: 20px;
                box-shadow: 0 24px 70px rgba(0,0,0,.22);
            }

            .sc-identity-dialog::backdrop {
                background: rgba(25,20,15,.48);
                backdrop-filter: blur(4px);
            }

            .sc-identity-box {
                padding: 28px;
                color: #29231f;
                font-family: inherit;
            }

            .sc-identity-eyebrow {
                color: #927b62;
                font-size: 11px;
                font-weight: 700;
                letter-spacing: .13em;
                margin: 0 0 9px;
            }

            .sc-identity-title {
                font-family: Georgia, serif;
                font-size: 23px;
                margin: 0 0 9px;
            }

            .sc-identity-desc {
                font-size: 13px;
                line-height: 1.6;
                color: #82776c;
                margin: 0 0 22px;
            }

            .sc-identity-card {
                background: #f7f5f1;
                border: 1px solid #eee7dd;
                border-radius: 12px;
                padding: 17px;
                margin-bottom: 19px;
            }

            .sc-identity-card small {
                display: block;
                color: #8c8073;
                font-size: 11px;
                margin-bottom: 8px;
            }

            .sc-identity-number {
                font-size: 18px;
                font-weight: 700;
                letter-spacing: .07em;
            }

            .sc-identity-success {
                color: #397653;
                font-size: 12px;
                margin-top: 9px;
            }

            .sc-identity-label {
                display: block;
                font-size: 13px;
                font-weight: 650;
                margin-bottom: 8px;
            }

            .sc-identity-input {
                width: 100%;
                height: 47px;
                box-sizing: border-box;
                border: 1px solid #d9cec0;
                border-radius: 10px;
                padding: 0 13px;
                font: inherit;
                font-size: 15px;
                outline: none;
            }

            .sc-identity-input:focus {
                border-color: #92704e;
                box-shadow: 0 0 0 3px rgba(146,112,78,.12);
            }

            .sc-identity-note {
                font-size: 12px;
                line-height: 1.6;
                color: #887e73;
                margin-top: 10px;
            }

            .sc-identity-error {
                color: #b42318;
                font-size: 12px;
                min-height: 18px;
                margin-top: 8px;
            }

            .sc-identity-actions {
                display: flex;
                justify-content: flex-end;
                gap: 10px;
                margin-top: 23px;
            }

            .sc-identity-btn {
                border: 0;
                border-radius: 9px;
                padding: 12px 19px;
                font: inherit;
                font-size: 13px;
                font-weight: 700;
                cursor: pointer;
            }

            .sc-identity-cancel {
                background: #f1eee9;
                color: #65594d;
            }

            .sc-identity-submit {
                background: #493326;
                color: white;
            }

            .sc-identity-btn:disabled {
                opacity: .55;
                cursor: wait;
            }

            .sc-identity-hidden {
                display: none !important;
            }
        `;

        document.head.appendChild(style);

        const dialog = document.createElement("dialog");
        dialog.className = "sc-identity-dialog";

        const box = create("div", "sc-identity-box");

        const eyebrow = create(
            "p",
            "sc-identity-eyebrow",
            "THỦ TỤC NHẬN PHÒNG"
        );

        const title = create(
            "h2",
            "sc-identity-title",
            "Xác nhận thông tin khách hàng"
        );

        const desc = create(
            "p",
            "sc-identity-desc",
            "Vui lòng đối chiếu giấy tờ tùy thân của khách trước khi xác nhận nhận phòng."
        );

        const identityCard = create("div", "sc-identity-card");

        const identityLabel = create(
            "small",
            "",
            "CCCD khách hàng"
        );

        const identityNumber = create(
            "div",
            "sc-identity-number",
            ""
        );

        const identityStatus = create(
            "div",
            "sc-identity-success",
            ""
        );

        identityCard.append(
            identityLabel,
            identityNumber,
            identityStatus
        );

        const inputArea = create("div");
        const earlyArea = create("label", "sc-identity-note");
        const earlyCheckbox = document.createElement("input");

        earlyCheckbox.type = "checkbox";
        earlyCheckbox.style.marginRight = "8px";

        earlyArea.append(
            earlyCheckbox,
            document.createTextNode(
                "Xác nhận cho khách nhận phòng sớm sau khi đã kiểm tra phòng sẵn sàng."
            )
        );

        earlyArea.classList.add("sc-identity-hidden");

        const label = create(
            "label",
            "sc-identity-label",
            "Số căn cước công dân"
        );

        const input = document.createElement("input");
        input.className = "sc-identity-input";
        input.type = "text";
        input.inputMode = "numeric";
        input.maxLength = 12;
        input.autocomplete = "off";
        input.placeholder = "Nhập đủ 12 chữ số";

        label.appendChild(input);

        const hint = create(
            "p",
            "sc-identity-note",
            "CCCD sẽ được mã hóa và lưu vào hồ sơ khách hàng."
        );

        inputArea.append(label, hint);

        const note = create(
            "p",
            "sc-identity-note",
            "Thông tin khách hàng được lấy từ hồ sơ đã đăng ký. Nhân viên chỉ cần đối chiếu giấy tờ thực tế."
        );

        const error = create("p", "sc-identity-error");

        const actions = create("div", "sc-identity-actions");

        const cancel = create(
            "button",
            "sc-identity-btn sc-identity-cancel",
            "Hủy"
        );

        cancel.type = "button";

        const submit = create(
            "button",
            "sc-identity-btn sc-identity-submit",
            "Xác nhận nhận phòng"
        );

        submit.type = "button";

        actions.append(cancel, submit);

        box.append(
            eyebrow,
            title,
            desc,
            identityCard,
            earlyArea,
            inputArea,
            note,
            error,
            actions
        );

        dialog.appendChild(box);
        document.body.appendChild(dialog);

        cancel.addEventListener("click", () => dialog.close());

        input.addEventListener("input", () => {
            input.value = input.value.replace(/\D/g, "").slice(0, 12);
            error.textContent = "";
        });

        return {
            dialog,
            identityCard,
            identityNumber,
            identityStatus,
            inputArea,
            input,
            earlyArea,
            earlyCheckbox,
            note,
            error,
            submit
        };
    }

    const checkInDialog = createCheckInDialog();

    async function openCheckIn(item) {
        const ui = checkInDialog;

        ui.error.textContent = "";
        ui.input.value = "";
        ui.earlyCheckbox.checked = false;
        ui.note.textContent = "Thông tin khách hàng được lấy từ hồ sơ đã đăng ký. Nhân viên chỉ cần đối chiếu giấy tờ thực tế.";

        const today = new Date();
        today.setHours(0, 0, 0, 0);

        const scheduledCheckIn = item.checkIn
            ? new Date(`${item.checkIn}T00:00:00`)
            : null;

        const isEarlyArrival = scheduledCheckIn && scheduledCheckIn > today;

        ui.earlyArea.classList.toggle(
            "sc-identity-hidden",
            !isEarlyArrival
        );

        if (isEarlyArrival) {
            ui.note.textContent = "Khách đến trước ngày nhận phòng. Chỉ xác nhận nhận sớm khi phòng thực tế đã sẵn sàng và không trùng lịch đặt khác.";
        }

        ui.submit.disabled = true;
        ui.submit.textContent = "Đang kiểm tra...";
        ui.inputArea.classList.add("sc-identity-hidden");
        ui.identityCard.classList.remove("sc-identity-hidden");

        ui.dialog.showModal();

        let hasCccd = false;

        try {
            const data = await api(
                `/api/staff/bookings/${item.id}/cccd`
            );

            hasCccd = data.hasCccd === true;

            if (hasCccd) {
                ui.identityNumber.textContent =
                    data.identityNumber || "Đã có CCCD";

                ui.identityStatus.textContent =
                    "✓ CCCD đã lưu trong hồ sơ khách hàng";

                ui.inputArea.classList.add("sc-identity-hidden");

                ui.note.textContent =
                    "Không cần nhập lại CCCD. Nhân viên chỉ cần đối chiếu giấy tờ thực tế của khách.";
            } else {
                ui.identityNumber.textContent =
                    "Chưa có thông tin";

                ui.identityStatus.textContent =
                    "Cần bổ sung CCCD cho khách hàng";

                ui.inputArea.classList.remove("sc-identity-hidden");

                ui.note.textContent =
                    "CCCD sẽ được mã hóa và lưu vào hồ sơ khách hàng để sử dụng cho những lần đặt phòng tiếp theo.";

                ui.input.focus();
            }

            if (isEarlyArrival) {
                ui.note.textContent =
                    "Khách đến trước ngày nhận phòng. Chỉ xác nhận nhận sớm khi phòng thực tế đã sẵn sàng và không trùng lịch đặt khác.";
            }

            ui.submit.disabled = false;

            ui.submit.textContent = hasCccd
                ? "Xác nhận và Check-in"
                : "Xác nhận nhận phòng";

        } catch (error) {
            ui.error.textContent = error.message;
            ui.submit.disabled = true;
            ui.submit.textContent = "Không thể tiếp tục";
            return;
        }

        ui.submit.onclick = async () => {
            let cccd = null;

            if (!hasCccd) {
                cccd = ui.input.value.trim();

                if (!/^[0-9]{12}$/.test(cccd)) {
                    ui.error.textContent =
                        "CCCD phải gồm đúng 12 chữ số.";

                    ui.input.focus();
                    return;
                }
            }

            ui.submit.disabled = true;
            ui.submit.textContent = "Đang xử lý...";
            ui.error.textContent = "";

            try {
                const result = await postCheckIn(
                    item.id,
                    cccd,
                    ui.earlyCheckbox.checked
                );

                ui.dialog.close();

                s.notify(
                    result.message || "Nhận phòng thành công.",
                    false
                );

                await load();

            } catch (error) {
                ui.error.textContent = error.message;
                ui.submit.disabled = false;

                ui.submit.textContent = hasCccd
                    ? "Xác nhận và Check-in"
                    : "Lưu CCCD và nhận phòng";
            }
        };
    }

    async function markNoShow(item) {
    const confirmed = window.confirm(
        `Xác nhận khách không đến nhận phòng đơn #${item.id}?\n` +
        "Tiền cọc đã thanh toán sẽ không được hoàn lại."
    );

    if (!confirmed) return;

    try {
        const token = await getCsrfToken();

        await api(
            `/api/staff/bookings/${item.id}/no-show`,
            {
                method: "POST",
                headers: {
                    "X-CSRF-TOKEN": token
                }
            }
        );

        s.notify(
            "Đã ghi nhận khách không đến nhận phòng.",
            false
        );

        await load();

    } catch (error) {
        s.notify(error.message, true);
    }
}

    function render() {
        const page = create("div", "sc-page");
        const stats = create("div", "sc-stats");

        const arriving = bookings.filter(x =>
            ["Đã xác nhận", "Đã đặt cọc"].includes(x.status)
        );

        const staying = bookings.filter(
            x => x.status === "Đã nhận phòng"
        );

        stats.append(
            card("Chờ nhận phòng", arriving.length, "↗", "arrival"),
            card("Đang lưu trú", staying.length, "▣", "staying"),
            card(
                "Tổng đơn đang xử lý",
                arriving.length + staying.length,
                "▤",
                "checkout"
            )
        );

        const panel = create("section", "sc-panel");
        const heading = create("div", "sc-panel-head");

        heading.appendChild(
            create("h2", "", "Danh sách thủ tục")
        );

        heading.appendChild(
            create(
                "span",
                "sc-panel-count",
                `${arriving.length + staying.length} đơn`
            )
        );

        const filters = create("div", "sc-filters");

        const search = document.createElement("input");
        search.type = "search";
        search.placeholder = "Mã đơn, tên khách, số phòng...";
        search.value = keyword;

        const statusSelect = document.createElement("select");

        [
            "Tất cả",
            "Chờ nhận phòng",
            "Đang lưu trú",
            "No-show"
        ].forEach(x => {
            statusSelect.add(
                new Option(
                    x === "No-show" ? "Khách không đến" : x,
                    x
                )
            );
        });

        statusSelect.value = filter;

        filters.append(search, statusSelect);

        const counter = create("p", "sc-result");
        const output = create("div");

        function update() {
            keyword = search.value.trim().toLocaleLowerCase("vi-VN");
            filter = statusSelect.value;

            const filtered = bookings.filter(item => {
                const active = [
                    "Đã xác nhận",
                    "Đã đặt cọc",
                    "Đã nhận phòng",
                    "No-show"
                ].includes(item.status);

                const matchText = [
                    item.id,
                    item.customer,
                    item.roomNumber
                ].join(" ").toLocaleLowerCase("vi-VN")
                    .includes(keyword);

                const matchStatus =
                (
                    filter === "Tất cả" &&
                    item.status !== "No-show"
                ) ||
                (
                    filter === "Chờ nhận phòng" &&
                    ["Đã xác nhận", "Đã đặt cọc"].includes(item.status)
                ) ||
                (
                    filter === "Đang lưu trú" &&
                    item.status === "Đã nhận phòng"
                ) ||
                (
                    filter === "No-show" &&
                    item.status === "No-show"
                );

                return active && matchText && matchStatus;
            });

            counter.textContent =
                `Hiển thị ${filtered.length} đơn`;

            const rows = filtered.map(item => {
                const actions = create("div", "sc-actions");

                if (
                    ["Đã xác nhận", "Đã đặt cọc"].includes(item.status)
                ) {
                    const today = new Date();
                    today.setHours(0, 0, 0, 0);

                    const arrivalDate = new Date(
                        String(item.checkIn).slice(0, 10) + "T00:00:00"
                    );

                    const departureDate = new Date(
                        String(item.checkOut).slice(0, 10) + "T00:00:00"
                    );

                    if (departureDate > today) {
                        const button = create(
                            "button",
                            "sc-button",
                            "Nhận phòng"
                        );

                        button.type = "button";

                        button.addEventListener(
                            "click",
                            () => openCheckIn(item)
                        );

                        actions.appendChild(button);
                    }

                    if (arrivalDate < today) {
                        const noShowButton = create(
                            "button",
                            "sc-button sc-button-noshow",
                            "Khách không đến"
                        );

                        noShowButton.type = "button";

                        noShowButton.addEventListener(
                            "click",
                            () => markNoShow(item)
                        );

                        actions.appendChild(noShowButton);
                    }
                }

                if (item.status === "Đã nhận phòng") {
                    const button = create(
                        "button",
                        "sc-button",
                        "Trả phòng"
                    );

                    button.type = "button";

                    button.addEventListener("click", () => {
                        s.action(
                            `bookings/${item.id}/check-out`,
                            `Xác nhận khách trả phòng đơn #${item.id}?`,
                            load
                        );
                    });

                    actions.appendChild(button);
                }

                return [
                    create("strong", "sc-id", `#${item.id}`),
                    create("strong", "sc-customer", item.customer),
                    create("strong", "", item.roomNumber),
                    s.date(item.checkIn),
                    s.date(item.checkOut),
                    badge(item.status),
                    actions
                ];
            });

            output.replaceChildren(
                s.table(
                    [
                        "Mã đơn",
                        "Khách hàng",
                        "Phòng",
                        "Ngày nhận",
                        "Ngày trả",
                        "Trạng thái",
                        "Thao tác"
                    ],
                    rows
                )
            );
        }

        search.addEventListener("input", update);
        statusSelect.addEventListener("change", update);

        panel.append(heading, filters, counter, output);
        page.append(stats, panel);

        s.content.replaceChildren(page);

        update();
    }

    async function load() {
        try {
            const data = await s.api("bookings");

            bookings = Array.isArray(data.items)
                ? data.items
                : [];

            render();

        } catch (error) {
            s.notify(
                error.message || "Không tải được danh sách.",
                true
            );
        }
    }

    load();
});
