"use strict";

window.evaluateRecommendations = async function (
    checkIn,
    checkOut
) {
    async function getCandidates(useHistory) {
        const params = new URLSearchParams({
            checkIn,
            checkOut,
            useHistory: String(useHistory)
        });

        const response = await fetch(
            `/api/recommendations/mine/evaluation?${params}`,
            {
                credentials: "same-origin",
                cache: "no-store"
            }
        );

        if (!response.ok) {
            throw new Error(
                `Lỗi API: ${response.status} ${response.statusText}`
            );
        }

        const data = await response.json();

        if (!response.ok) {
            throw new Error(
                data.message || "Không thể lấy dữ liệu."
            );
        }

        return data.evaluationCandidates || [];
    }

    const candidates = await getCandidates(true);
    const withoutHistory = await getCandidates(false);

    if (candidates.length === 0) {
        console.warn("Không có phòng khả dụng.");
        return;
    }

    // Hiển thị thông tin phòng để đánh giá độc lập
    console.table(
        candidates.map(x => ({
            MaPhong: x.roomId,
            SoPhong: x.roomNumber,
            TenPhong: x.roomName,
            TongGia: x.totalPrice,
            SucChua: x.adultsCapacity,
            DienTich: x.area
        }))
    );

    const relevance = new Map();

    for (const room of candidates) {
        let valid = false;

        while (!valid) {
            const value = prompt(
                `Đánh giá mức độ phù hợp:\n` +
                `${room.roomName}\n` +
                `Tổng giá: ${room.totalPrice.toLocaleString("vi-VN")} đ\n` +
                `Sức chứa: ${room.adultsCapacity}\n` +
                `Diện tích: ${room.area} m²\n\n` +
                `0 - Không phù hợp\n` +
                `1 - Ít phù hợp\n` +
                `2 - Phù hợp\n` +
                `3 - Rất phù hợp`
            );

            if (value === null) {
                console.warn("Đã hủy thực nghiệm.");
                return;
            }

            if (/^[0-3]$/.test(value.trim())) {
                relevance.set(
                    room.roomId,
                    Number(value)
                );

                valid = true;
            }
        }
    }

    function rankRooms(rooms, scoreFn) {
        const sorted = [...rooms].sort((a, b) =>
            scoreFn(b) - scoreFn(a) ||
            a.totalPrice - b.totalPrice ||
            a.roomId - b.roomId
        );

        const selected = [];
        const types = new Set();

        // Ưu tiên đa dạng loại phòng
        for (const room of sorted) {
            if (!types.has(room.roomTypeId)) {
                selected.push(room);
                types.add(room.roomTypeId);
            }

            if (selected.length === 5) break;
        }

        const selectedIds = new Set(
            selected.map(x => x.roomId)
        );

        // Bổ sung nếu chưa đủ 5 phòng
        for (const room of sorted) {
            if (selected.length === 5) break;

            if (!selectedIds.has(room.roomId)) {
                selected.push(room);
                selectedIds.add(room.roomId);
            }
        }

        return selected.sort((a, b) =>
                scoreFn(b) - scoreFn(a) ||
                a.totalPrice - b.totalPrice ||
                a.roomId - b.roomId
        );
    }

    function dcg(values) {
        return values.slice(0, 5).reduce(
            (sum, rel, index) =>
                sum +
                (Math.pow(2, rel) - 1) /
                Math.log2(index + 2),
            0
        );
    }

    const ideal = [...relevance.values()]
        .sort((a, b) => b - a)
        .slice(0, 5);

    const idcg = dcg(ideal);

    function evaluate(name, rooms, scoreFn) {
        const ranked = rankRooms(rooms, scoreFn);

        const rels = ranked.map(
            x => relevance.get(x.roomId) ?? 0
        );

        const precision =
            rels.filter(x => x >= 2).length / 5;

        const dcgValue = dcg(rels);

        const ndcg = idcg > 0
            ? dcgValue / idcg
            : 0;

        return {
            PhuongPhap: name,
            SoPhong: ranked.length,
            Top5: ranked.map(
                x => x.roomNumber
            ).join(", "),
            Relevance: rels.join(", "),
            Precision5: Number(precision.toFixed(4)),
            NDCG5: Number(ndcg.toFixed(4))
        };
    }

    const results = [
        evaluate(
            "Content-Based",
            candidates,
            x => x.contentBasedScore
        ),

        evaluate(
            "Weighted Scoring",
            candidates,
            x => x.weightedScoringScore
        ),

        evaluate(
            "Hybrid 30:70",
            candidates,
            x => 0.3 * x.contentBasedScore +
                 0.7 * x.weightedScoringScore
        ),

        evaluate(
            "Hybrid 50:50",
            candidates,
            x => x.score
        ),

        evaluate(
            "Hybrid 70:30",
            candidates,
            x => 0.7 * x.contentBasedScore +
                 0.3 * x.weightedScoringScore
        ),

        evaluate(
            "Hybrid 50:50 không lịch sử",
            withoutHistory,
            x => x.score
        )
    ];

    console.log(
        "Tổng số phòng ứng viên:",
        candidates.length
    );

    console.log("Ngày nhận:", checkIn);
    console.log("Ngày trả:", checkOut);

    console.table(results);

    window.lastEvaluation = {
        checkIn,
        checkOut,
        totalCandidates: candidates.length,
        labels: Object.fromEntries(relevance),
        candidates,
        withoutHistory,
        results
    };

    return results;
};