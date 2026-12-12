"use strict";

window.extendStay = async function (
    item,
    onSuccess,
    onError
) {
    const oldDate = String(item.checkOut).slice(0, 10);

    const newDate = window.prompt(
        `Gia hạn đơn #${item.id}\n` +
        `Ngày trả phòng hiện tại: ${oldDate}\n\n` +
        "Nhập ngày trả phòng mới (YYYY-MM-DD):"
    );

    if (newDate === null) return;

    const value = newDate.trim();

    if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) {
        onError("Ngày trả phòng không đúng định dạng.");
        return;
    }

    if (value <= oldDate) {
        onError(
            "Ngày trả mới phải sau ngày trả hiện tại."
        );
        return;
    }

    async function request(url, options = {}) {
        const response = await fetch(url, {
            credentials: "same-origin",
            cache: "no-store",
            ...options
        });

        const result = await response.json()
            .catch(() => ({}));

        if (!response.ok) {
            throw new Error(
                result.message ||
                result.title ||
                "Không thể thực hiện yêu cầu."
            );
        }

        return result;
    }

    const money = amount =>
        new Intl.NumberFormat("vi-VN", {
            style: "currency",
            currency: "VND"
        }).format(amount);

    try {
        const csrf = await request(
            "/api/account/csrf-token"
        );

        if (!csrf.csrfToken) {
            throw new Error(
                "Không lấy được mã bảo mật."
            );
        }

        async function submit(body) {
            return request(
                `/api/management/bookings/${item.id}/extend`,
                {
                    method: "POST",
                    headers: {
                        "Content-Type": "application/json",
                        "X-CSRF-TOKEN": csrf.csrfToken
                    },
                    body: JSON.stringify(body)
                }
            );
        }

        const preview = await submit({
            newCheckOut: value,
            confirm: false
        });

        const confirmed = window.confirm(
            `Xác nhận gia hạn đơn #${item.id}?\n\n` +
            `Ngày trả mới: ${value}\n` +
            `Số đêm gia hạn: ${preview.extraNights}\n` +
            `Chi phí phát sinh: ${money(preview.additionalAmount)}\n` +
            `Tổng tiền phòng mới: ${money(preview.newTotal)}`
        );

        if (!confirmed) return;

        const result = await submit({
            newCheckOut: value,
            confirm: true,
            expectedOldCheckOut: preview.oldCheckOut,
            expectedAdditionalAmount: preview.additionalAmount
        });

        await onSuccess(result.message);

    } catch (error) {
        onError(error.message);
    }
};