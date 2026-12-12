
using System.Data;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using QuanLyKhachSan.API.Data;
using QuanLyKhachSan.API.Data.Entities;

namespace QuanLyKhachSan.API.Controllers;

public class StaffCheckInDto
{
    public string? CCCD { get; set; }
    public bool ChoPhepNhanSom { get; set; }
}

public class StaffChangeRoomDto
{
    public int ChiTietDatPhongId { get; set; }
    public int MaPhongMoi { get; set; }
    public string? LyDo { get; set; }
}

[ApiController]
[Route("api/staff")]
[Authorize(Roles = "Staff")]
public class StaffController : ControllerBase
{
    private readonly HotelDbContext _db;
    private readonly IAntiforgery _antiforgery;

    public StaffController(
        HotelDbContext db,
        IAntiforgery antiforgery)
    {
        _db = db;
        _antiforgery = antiforgery;
    }

    private async Task<bool> ValidCsrf()
    {
        try
        {
            await _antiforgery.ValidateRequestAsync(HttpContext);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private int? AccountId()
    {
        return int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier),
            out int id
        ) ? id : null;
    }
    
    private async Task<decimal?> GetRoomRateAsync(
        int maLoaiPhong,
        DateOnly effectiveDate,
        IDbContextTransaction? transaction = null)
    {
        var connection = _db.Database.GetDbConnection();
        bool shouldClose = connection.State != ConnectionState.Open;

        if (shouldClose)
            await connection.OpenAsync();

        try
        {
            await using var command = connection.CreateCommand();

            if (transaction != null)
                command.Transaction = transaction.GetDbTransaction();

            command.CommandText = @"
    SELECT COALESCE(
        (
            SELECT TOP (1) bg.GiaPhong
            FROM dbo.BangGiaPhong bg
            WHERE bg.MaLoaiPhong = @MaLoaiPhong
            AND bg.TuNgay <= @NgayApDung
            AND (bg.DenNgay IS NULL OR bg.DenNgay >= @NgayApDung)
            ORDER BY bg.TuNgay DESC, bg.MaBangGia DESC
        ),
        (
            SELECT lp.GiaCoBan
            FROM dbo.LoaiPhong lp
            WHERE lp.MaLoaiPhong = @MaLoaiPhong
        )
    );";

            var typeParam = command.CreateParameter();
            typeParam.ParameterName = "@MaLoaiPhong";
            typeParam.DbType = DbType.Int32;
            typeParam.Value = maLoaiPhong;
            command.Parameters.Add(typeParam);

            var dateParam = command.CreateParameter();
            dateParam.ParameterName = "@NgayApDung";
            dateParam.DbType = DbType.Date;
            dateParam.Value = effectiveDate.ToDateTime(TimeOnly.MinValue);
            command.Parameters.Add(dateParam);

            var result = await command.ExecuteScalarAsync();

            if (result == null || result == DBNull.Value)
                return null;

            return Convert.ToDecimal(result);
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    private static int CalculateRemainingNights(
        DatPhong booking,
        ChiTietDatPhong detail,
        DateOnly today)
    {
        if (booking.TrangThai != "Đã nhận phòng")
            return Math.Max(0, detail.SoDem);

        var effectiveStart = today > booking.NgayNhanPhong
            ? today
            : booking.NgayNhanPhong;

        return Math.Max(
            0,
            booking.NgayTraPhong.DayNumber - effectiveStart.DayNumber
        );
    }


    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        var pending = await _db.Set<DatPhong>()
            .CountAsync(x => x.TrangThai == "Chờ xác nhận");

        var arrivalsToday = await _db.Set<DatPhong>()
            .CountAsync(x =>
                x.NgayNhanPhong == today &&
                (x.TrangThai == "Đã xác nhận" ||
                 x.TrangThai == "Đã đặt cọc"));

        var checkedIn = await _db.Set<DatPhong>()
            .CountAsync(x => x.TrangThai == "Đã nhận phòng");

        var cleaning = await _db.Set<Phong>()
            .CountAsync(x => x.TrangThai == "Đang dọn");

        return Ok(new
        {
            pending,
            arrivalsToday,
            checkedIn,
            cleaning
        });
    }

    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings()
    {
        var items = await (
            from booking in _db.Set<DatPhong>()
            join customer in _db.Set<KhachHang>()
                on booking.MaKhachHang equals customer.MaKhachHang
            join detail in _db.Set<ChiTietDatPhong>()
                on booking.MaDatPhong equals detail.MaDatPhong
            join room in _db.Set<Phong>()
                on detail.MaPhong equals room.MaPhong
            join type in _db.Set<LoaiPhong>()
                on room.MaLoaiPhong equals type.MaLoaiPhong
            orderby booking.MaDatPhong descending
            select new
            {
                id = booking.MaDatPhong,
                detailId = detail.MaChiTietDatPhong,
                roomId = room.MaPhong,
                customer = customer.HoTen,
                roomNumber = room.SoPhong,
                roomType = type.TenLoaiPhong,
                checkIn = booking.NgayNhanPhong,
                checkOut = booking.NgayTraPhong,
                status = booking.TrangThai
            }
        ).AsNoTracking().ToListAsync();

        return Ok(new { items });
    }

    [HttpGet("bookings/{id:int}/cccd")]
    public async Task<IActionResult> GetBookingCCCD(int id)
    {
        var booking = await _db.Set<DatPhong>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaDatPhong == id);

        if (booking == null)
        {
            return NotFound(new
            {
                message = "Không tìm thấy đơn đặt phòng."
            });
        }

        var customer = await _db.Set<KhachHang>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.MaKhachHang == booking.MaKhachHang);

        if (customer == null)
        {
            return NotFound(new
            {
                message = "Không tìm thấy khách hàng."
            });
        }

        if (string.IsNullOrWhiteSpace(customer.CCCD))
        {
            return Ok(new
            {
                hasCccd = false,
                identityNumber = (string?)null
            });
        }

        var connection = _db.Database.GetDbConnection();

        bool shouldClose =
            connection.State != ConnectionState.Open;

        if (shouldClose)
            await connection.OpenAsync();

        try
        {
            await using var command = connection.CreateCommand();

            command.CommandText =
                "dbo.Staff_ReadCustomerCCCD";

            command.CommandType =
                CommandType.StoredProcedure;

            var idParam = command.CreateParameter();
            idParam.ParameterName = "@Id";
            idParam.Value = customer.MaKhachHang;
            command.Parameters.Add(idParam);

            var revealParam = command.CreateParameter();
            revealParam.ParameterName = "@Reveal";
            revealParam.Value = false;
            command.Parameters.Add(revealParam);

            var result = await command.ExecuteScalarAsync();

            if (result == null || result == DBNull.Value)
            {
                return StatusCode(500, new
                {
                    message = "Không thể đọc thông tin CCCD."
                });
            }

            return Ok(new
            {
                hasCccd = true,
                identityNumber = result.ToString()
            });
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    [HttpPost("bookings/{id:int}/confirm")]
    public async Task<IActionResult> Confirm(int id)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        int? accountId = AccountId();

        if (!accountId.HasValue)
            return Unauthorized();

        var employeeId = await _db.Set<NhanVien>()
            .AsNoTracking()
            .Where(x => x.MaTaiKhoan == accountId.Value)
            .Select(x => (int?)x.MaNhanVien)
            .FirstOrDefaultAsync();

        if (!employeeId.HasValue)
        {
            return BadRequest(new
            {
                message = "Không tìm thấy hồ sơ nhân viên."
            });
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        int affected = await _db.Set<DatPhong>()
            .Where(x =>
                x.MaDatPhong == id &&
                x.TrangThai == "Chờ xác nhận" &&
                x.NgayNhanPhong >= today)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.TrangThai, "Đã xác nhận")
                .SetProperty(x => x.NgayXacNhan, DateTime.Now)
                .SetProperty(x => x.MaNhanVienXacNhan, employeeId.Value));

        if (affected == 0)
        {
            return BadRequest(new
            {
                message = "Không thể xác nhận đơn này."
            });
        }

        return Ok(new
        {
            success = true,
            message = "Đã xác nhận đơn."
        });
    }

    [HttpGet("bookings/{id:int}/available-rooms")]
    public async Task<IActionResult> AvailableRooms(
        int id,
        [FromQuery] int detailId)
    {
        var booking = await _db.Set<DatPhong>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaDatPhong == id);

        if (booking == null)
            return NotFound(new { message = "Không tìm thấy đơn đặt phòng." });

        if (booking.TrangThai is not ("Đã xác nhận" or "Đã đặt cọc" or "Đã nhận phòng"))
            return BadRequest(new { message = "Đơn không đủ điều kiện đổi phòng." });

        var detail = await _db.Set<ChiTietDatPhong>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.MaChiTietDatPhong == detailId &&
                x.MaDatPhong == id);

        if (detail == null)
            return NotFound(new { message = "Không tìm thấy phòng trong đơn." });

        var currentRoom = await _db.Set<Phong>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaPhong == detail.MaPhong);

        if (currentRoom == null)
            return NotFound(new { message = "Không tìm thấy phòng hiện tại." });

        var currentType = await _db.Set<LoaiPhong>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.MaLoaiPhong == currentRoom.MaLoaiPhong);

        if (currentType == null)
            return NotFound(new { message = "Không tìm thấy loại phòng hiện tại." });

        var today = DateOnly.FromDateTime(DateTime.Today);
        int remainingNights = CalculateRemainingNights(booking, detail, today);
        int usedNights = Math.Max(0, detail.SoDem - remainingNights);
        DateOnly priceDate = booking.TrangThai == "Đã nhận phòng" && today > booking.NgayNhanPhong
            ? today
            : booking.NgayNhanPhong;

        decimal oldRate = detail.DonGia;
        decimal oldTotal = detail.ThanhTien;

        var activeStatuses = new[]
        {
            "Chờ xác nhận",
            "Đã xác nhận",
            "Đã đặt cọc",
            "Đã nhận phòng"
        };

        var occupiedRoomIds = await (
            from otherDetail in _db.Set<ChiTietDatPhong>()
            join otherBooking in _db.Set<DatPhong>()
                on otherDetail.MaDatPhong equals otherBooking.MaDatPhong
            where otherBooking.MaDatPhong != id
                && activeStatuses.Contains(otherBooking.TrangThai)
                && otherBooking.NgayNhanPhong < booking.NgayTraPhong
                && otherBooking.NgayTraPhong > booking.NgayNhanPhong
            select otherDetail.MaPhong
        ).Distinct().ToListAsync();

        var roomsInSameBooking = await _db.Set<ChiTietDatPhong>()
            .Where(x => x.MaDatPhong == id)
            .Select(x => x.MaPhong)
            .ToListAsync();

        var candidates = await (
            from room in _db.Set<Phong>().AsNoTracking()
            join type in _db.Set<LoaiPhong>().AsNoTracking()
                on room.MaLoaiPhong equals type.MaLoaiPhong
            where room.MaPhong != currentRoom.MaPhong
                && !roomsInSameBooking.Contains(room.MaPhong)
                && !occupiedRoomIds.Contains(room.MaPhong)
                && room.TrangThai == "Trống"
                && type.TrangThai
                && type.SucChuaNguoiLon >= booking.SoNguoiLon
                && type.SucChuaTreEm >= booking.SoTreEm
            orderby type.TenLoaiPhong, room.SoPhong
            select new
            {
                room.MaPhong,
                room.SoPhong,
                room.Tang,
                room.MaLoaiPhong,
                type.TenLoaiPhong
            }
        ).ToListAsync();

        var rooms = new List<object>();

        foreach (var candidate in candidates)
        {
            decimal? rateValue = await GetRoomRateAsync(candidate.MaLoaiPhong, priceDate);
            decimal newRate = rateValue ?? 0m;
            decimal newTotal = (oldRate * usedNights) + (newRate * remainingNights);
            decimal difference = newTotal - oldTotal;

            rooms.Add(new
            {
                id = candidate.MaPhong,
                number = candidate.SoPhong,
                floor = candidate.Tang,
                roomType = candidate.TenLoaiPhong,
                pricePerNight = newRate,
                totalPrice = newTotal,
                priceDifference = difference,
                remainingNights
            });
        }

        return Ok(new
        {
            currentRoom = new
            {
                number = currentRoom.SoPhong,
                roomType = currentType.TenLoaiPhong,
                totalPrice = oldTotal
            },
            items = rooms
        });
    }

    [HttpPost("bookings/{id:int}/change-room")]
    public async Task<IActionResult> ChangeRoom(
        int id,
        [FromBody] StaffChangeRoomDto dto)
    {
        if (!await ValidCsrf())
            return BadRequest(new { message = "Mã bảo vệ không hợp lệ." });

        if (dto == null || dto.ChiTietDatPhongId <= 0 || dto.MaPhongMoi <= 0)
            return BadRequest(new { message = "Thông tin đổi phòng không hợp lệ." });

        await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

        try
        {
            var booking = await _db.Set<DatPhong>()
                .FirstOrDefaultAsync(x => x.MaDatPhong == id);

            if (booking == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { message = "Không tìm thấy đơn đặt phòng." });
            }

            if (booking.TrangThai is not ("Đã xác nhận" or "Đã đặt cọc" or "Đã nhận phòng"))
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Đơn không đủ điều kiện đổi phòng." });
            }

            var detail = await _db.Set<ChiTietDatPhong>()
                .FirstOrDefaultAsync(x => x.MaChiTietDatPhong == dto.ChiTietDatPhongId && x.MaDatPhong == id);

            if (detail == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { message = "Không tìm thấy phòng trong đơn." });
            }

            if (detail.MaPhong == dto.MaPhongMoi)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Phòng mới đang trùng với phòng hiện tại." });
            }

            var oldRoom = await _db.Set<Phong>().FirstOrDefaultAsync(x => x.MaPhong == detail.MaPhong);
            var newRoom = await _db.Set<Phong>().FirstOrDefaultAsync(x => x.MaPhong == dto.MaPhongMoi);

            if (oldRoom == null || newRoom == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new { message = "Không tìm thấy phòng cần đổi." });
            }

            int? accountId = AccountId();

            if (!accountId.HasValue)
            {
                await transaction.RollbackAsync();
                return Unauthorized();
            }

            var employeeId = await _db.Set<NhanVien>()
                .Where(x => x.MaTaiKhoan == accountId.Value)
                .Select(x => (int?)x.MaNhanVien)
                .FirstOrDefaultAsync();

            if (!employeeId.HasValue)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Không tìm thấy hồ sơ nhân viên."
                });
            }

            if (newRoom.TrangThai != "Trống")
            {
                await transaction.RollbackAsync();
                return Conflict(new { message = "Phòng mới hiện không trống. Vui lòng chọn phòng khác." });
            }

            var newType = await _db.Set<LoaiPhong>()
                .FirstOrDefaultAsync(x => x.MaLoaiPhong == newRoom.MaLoaiPhong && x.TrangThai);

            if (newType == null)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Loại phòng mới hiện không được kinh doanh." });
            }

            if (newType.SucChuaNguoiLon < booking.SoNguoiLon || newType.SucChuaTreEm < booking.SoTreEm)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Phòng mới không đủ sức chứa số người trong đơn." });
            }

            var activeStatuses = new[] { "Chờ xác nhận", "Đã xác nhận", "Đã đặt cọc", "Đã nhận phòng" };

            bool hasOverlap = await (
                from otherDetail in _db.Set<ChiTietDatPhong>()
                join otherBooking in _db.Set<DatPhong>() on otherDetail.MaDatPhong equals otherBooking.MaDatPhong
                where otherDetail.MaPhong == newRoom.MaPhong
                    && otherBooking.MaDatPhong != id
                    && activeStatuses.Contains(otherBooking.TrangThai)
                    && otherBooking.NgayNhanPhong < booking.NgayTraPhong
                    && otherBooking.NgayTraPhong > booking.NgayNhanPhong
                select otherDetail.MaChiTietDatPhong
            ).AnyAsync();

            if (hasOverlap)
            {
                await transaction.RollbackAsync();
                return Conflict(new { message = "Phòng mới đã có đơn đặt trùng thời gian." });
            }

            var today = DateOnly.FromDateTime(DateTime.Today);
            int remainingNights = CalculateRemainingNights(booking, detail, today);
            int usedNights = Math.Max(0, detail.SoDem - remainingNights);
            DateOnly priceDate = booking.TrangThai == "Đã nhận phòng" && today > booking.NgayNhanPhong
                ? today
                : booking.NgayNhanPhong;

            decimal oldTotal = detail.ThanhTien;
            decimal oldRate = detail.DonGia;
            int oldRoomId = oldRoom.MaPhong;

            string? lyDo = dto.LyDo?.Trim();

            if (lyDo?.Length > 500)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Lý do đổi phòng không được vượt quá 500 ký tự."
                });
            }

            decimal? newRateValue = await GetRoomRateAsync(
                newRoom.MaLoaiPhong,
                priceDate,
                transaction);
            if (!newRateValue.HasValue)
            {
                await transaction.RollbackAsync();
                return BadRequest(new { message = "Không xác định được giá phòng mới." });
            }

            decimal newRate = newRateValue.Value;
            decimal newTotal = (detail.DonGia * usedNights) + (newRate * remainingNights);
            decimal priceDifference = newTotal - oldTotal;

            if (booking.TrangThai == "Đã nhận phòng")
            {
                if (oldRoom.TrangThai != "Đang sử dụng")
                {
                    await transaction.RollbackAsync();
                    return Conflict(new { message = "Trạng thái phòng hiện tại không hợp lệ để đổi." });
                }

                int claimed = await _db.Set<Phong>()
                    .Where(x => x.MaPhong == newRoom.MaPhong && x.TrangThai == "Trống")
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.TrangThai, "Đang sử dụng"));

                if (claimed != 1)
                {
                    await transaction.RollbackAsync();
                    return Conflict(new { message = "Phòng mới vừa được sử dụng. Vui lòng tải lại danh sách." });
                }

                int released = await _db.Set<Phong>()
                    .Where(x => x.MaPhong == oldRoom.MaPhong && x.TrangThai == "Đang sử dụng")
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.TrangThai, "Đang dọn"));

                if (released != 1)
                {
                    await transaction.RollbackAsync();
                    return Conflict(new { message = "Không thể giải phóng phòng cũ. Vui lòng thử lại." });
                }
            }

            detail.MaPhong = newRoom.MaPhong;
            detail.DonGia = newRate;
            detail.ThanhTien = newTotal;

            var connection = _db.Database.GetDbConnection();

            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction.GetDbTransaction();

                command.CommandText = @"
                    INSERT INTO dbo.LichSuDoiPhong
                    (
                        MaDatPhong,
                        MaChiTietDatPhong,
                        MaPhongCu,
                        MaPhongMoi,
                        MaNhanVien,
                        GiaCu,
                        GiaMoi,
                        SoDemDieuChinh,
                        ChenhLech,
                        LyDo
                    )
                    VALUES
                    (
                        @MaDatPhong,
                        @MaChiTietDatPhong,
                        @MaPhongCu,
                        @MaPhongMoi,
                        @MaNhanVien,
                        @GiaCu,
                        @GiaMoi,
                        @SoDemDieuChinh,
                        @ChenhLech,
                        @LyDo
                    );";

                var parameters = new Dictionary<string, object?>
                {
                    ["@MaDatPhong"] = id,
                    ["@MaChiTietDatPhong"] = detail.MaChiTietDatPhong,
                    ["@MaPhongCu"] = oldRoomId,
                    ["@MaPhongMoi"] = newRoom.MaPhong,
                    ["@MaNhanVien"] = employeeId.Value,
                    ["@GiaCu"] = oldRate,
                    ["@GiaMoi"] = newRate,
                    ["@SoDemDieuChinh"] = remainingNights,
                    ["@ChenhLech"] = priceDifference,
                    ["@LyDo"] = string.IsNullOrWhiteSpace(lyDo)
                        ? DBNull.Value
                        : lyDo
                };

                foreach (var parameter in parameters)
                {
                    var dbParameter = command.CreateParameter();
                    dbParameter.ParameterName = parameter.Key;
                    dbParameter.Value = parameter.Value ?? DBNull.Value;
                    command.Parameters.Add(dbParameter);
                }

                await command.ExecuteNonQueryAsync();
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            string differenceMessage = priceDifference > 0
                ? $" Phụ thu: {priceDifference:N0} đồng."
                : priceDifference < 0
                    ? $" Giảm trừ: {Math.Abs(priceDifference):N0} đồng."
                    : " Giá không thay đổi.";

            return Ok(new
            {
                success = true,
                message = $"Đã đổi sang phòng {newRoom.SoPhong}.{differenceMessage}",
                oldTotal,
                newTotal,
                priceDifference,
                remainingNights,
                newRate
            });
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    [HttpPost("bookings/{id:int}/check-in")]
    public async Task<IActionResult> CheckIn(
        int id,
        [FromBody] StaffCheckInDto dto)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable);

        try
        {
            var booking = await _db.Set<DatPhong>()
                .FirstOrDefaultAsync(x =>
                    x.MaDatPhong == id &&
                    (x.TrangThai == "Đã xác nhận" ||
                     x.TrangThai == "Đã đặt cọc"));

            if (booking == null)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Đơn chưa đủ điều kiện nhận phòng."
                });
            }

            if (booking.NgayTraPhong <= today)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Đơn đã quá ngày trả phòng, không thể nhận phòng."
                });
            }

            if (booking.NgayNhanPhong > today && !dto.ChoPhepNhanSom)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Khách đến trước ngày nhận phòng. Nhân viên cần xác nhận nhận phòng sớm."
                });
            }

            var customer = await _db.Set<KhachHang>()
                .FirstOrDefaultAsync(x =>
                    x.MaKhachHang == booking.MaKhachHang);

            if (customer == null)
            {
                await transaction.RollbackAsync();
                return NotFound(new
                {
                    message = "Không tìm thấy hồ sơ khách hàng."
                });
            }

            if (string.IsNullOrWhiteSpace(customer.CCCD))
            {
                string cccd = dto?.CCCD?.Trim() ?? "";

                if (!Regex.IsMatch(cccd, @"^[0-9]{12}$"))
                {
                    await transaction.RollbackAsync();
                    return BadRequest(new
                    {
                        message = "Khách hàng chưa có CCCD. Vui lòng nhập đủ 12 chữ số."
                    });
                }

                var connection = _db.Database.GetDbConnection();

                await using var command = connection.CreateCommand();

                command.Transaction = transaction.GetDbTransaction();
                command.CommandText = "dbo.Staff_WriteCustomerCCCD";
                command.CommandType = CommandType.StoredProcedure;

                var idParam = command.CreateParameter();
                idParam.ParameterName = "@Id";
                idParam.Value = customer.MaKhachHang;
                command.Parameters.Add(idParam);

                var cccdParam = command.CreateParameter();
                cccdParam.ParameterName = "@CCCD";
                cccdParam.Value = cccd;
                command.Parameters.Add(cccdParam);

                await command.ExecuteScalarAsync();
            }

            var roomIds = await _db.Set<ChiTietDatPhong>()
                .Where(x => x.MaDatPhong == id)
                .Select(x => x.MaPhong)
                .ToListAsync();

            if (roomIds.Count == 0)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Đơn chưa có phòng được phân bổ."
                });
            }

            var activeStatuses = new[]
            {
                "Chờ xác nhận",
                "Đã xác nhận",
                "Đã đặt cọc",
                "Đã nhận phòng"
            };

            bool hasOverlappingBooking = await (
                from otherDetail in _db.Set<ChiTietDatPhong>()
                join otherBooking in _db.Set<DatPhong>()
                    on otherDetail.MaDatPhong equals otherBooking.MaDatPhong
                where roomIds.Contains(otherDetail.MaPhong)
                    && otherBooking.MaDatPhong != id
                    && activeStatuses.Contains(otherBooking.TrangThai)
                    && otherBooking.NgayNhanPhong < booking.NgayTraPhong
                    && otherBooking.NgayTraPhong > today
                select otherDetail.MaChiTietDatPhong
            ).AnyAsync();

            if (hasOverlappingBooking)
            {
                await transaction.RollbackAsync();
                return Conflict(new
                {
                    message = "Phòng đã có lịch đặt khác trùng với thời gian lưu trú. Không thể nhận phòng."
                });
            }

            int occupied = await _db.Set<Phong>()
                .CountAsync(x =>
                    roomIds.Contains(x.MaPhong) &&
                    x.TrangThai != "Trống");

            if (occupied > 0)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Chưa thể nhận phòng. Kiểm tra lịch và trạng thái phòng."
                });
            }

            booking.TrangThai = "Đã nhận phòng";

            int updatedRooms = await _db.Set<Phong>()
                .Where(x =>
                    roomIds.Contains(x.MaPhong) &&
                    x.TrangThai == "Trống")
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.TrangThai, "Đang sử dụng"));

            if (updatedRooms != roomIds.Distinct().Count())
            {
                await transaction.RollbackAsync();
                return Conflict(new
                {
                    message = "Trạng thái phòng đã thay đổi. Vui lòng thử lại."
                });
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                success = true,
                message = booking.NgayNhanPhong > today
                    ? "Đã xác nhận nhận phòng sớm thành công."
                    : "Nhận phòng thành công."
            });
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }
    
    [HttpPost("bookings/{id:int}/no-show")]
    public async Task<IActionResult> MarkNoShow(int id)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        int? accountId = AccountId();

        if (!accountId.HasValue)
        {
            return Unauthorized(new
            {
                message = "Không xác định được tài khoản nhân viên."
            });
        }

        var employeeId = await _db.Set<NhanVien>()
            .Where(x => x.MaTaiKhoan == accountId.Value)
            .Select(x => (int?)x.MaNhanVien)
            .FirstOrDefaultAsync();

        if (!employeeId.HasValue)
        {
            return BadRequest(new
            {
                message = "Không tìm thấy hồ sơ nhân viên."
            });
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable);

        try
        {
            var booking = await _db.Set<DatPhong>()
                .FirstOrDefaultAsync(x =>
                    x.MaDatPhong == id &&
                    (x.TrangThai == "Đã xác nhận" ||
                    x.TrangThai == "Đã đặt cọc"));

            if (booking == null)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "Đơn không đủ điều kiện ghi nhận No-show."
                });
            }

            if (booking.NgayNhanPhong >= today)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "Chỉ ghi nhận No-show khi đã qua ngày nhận phòng."
                });
            }

            var roomIds = await _db.Set<ChiTietDatPhong>()
                .Where(x => x.MaDatPhong == id)
                .Select(x => x.MaPhong)
                .Distinct()
                .ToListAsync();

            if (roomIds.Count == 0)
            {
                await transaction.RollbackAsync();

                return BadRequest(new
                {
                    message = "Đơn chưa có phòng được phân bổ."
                });
            }

            bool hasPendingCancellation = await _db
                .Set<YeuCauHuyPhong>()
                .AnyAsync(x =>
                    x.MaDatPhong == id &&
                    x.TrangThai == "Chờ xử lý");

            if (hasPendingCancellation)
            {
                return BadRequest(new
                {
                    message = "Đơn đang có yêu cầu hủy. Vui lòng xử lý yêu cầu trước."
                });
            }

            bool hasPendingPayment = await _db.Set<DatCoc>()
                .AnyAsync(x =>
                    x.MaDatPhong == id &&
                    (x.TrangThai == "Chờ thanh toán" ||
                    x.TrangThai == "Hết hạn"));

            if (hasPendingPayment)
            {
                return BadRequest(new
                {
                    message = "Đơn còn giao dịch cần đối soát."
                });
            }

            booking.TrangThai = "No-show";
            booking.MaNhanVienXacNhan = employeeId.Value;
            booking.NgayXacNhan = DateTime.Now;

            string note =
                $"No-show: Khách không đến nhận phòng. " +
                $"Nhân viên xác nhận lúc {DateTime.Now:dd/MM/yyyy HH:mm}.";

            booking.GhiChu = string.IsNullOrWhiteSpace(booking.GhiChu)
                ? note
                : booking.GhiChu + Environment.NewLine + note;

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                success = true,
                message = "Đã ghi nhận khách không đến nhận phòng. Tiền cọc được giữ theo chính sách."
            });
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }


    [HttpPost("bookings/{id:int}/check-out")]
    public async Task<IActionResult> CheckOut(int id)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable);

        try
        {
            var booking = await _db.Set<DatPhong>()
                .FirstOrDefaultAsync(x =>
                    x.MaDatPhong == id &&
                    x.TrangThai == "Đã nhận phòng");

            if (booking == null)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Đơn không ở trạng thái đã nhận phòng."
                });
            }

            var roomIds = await _db.Set<ChiTietDatPhong>()
                .Where(x => x.MaDatPhong == id)
                .Select(x => x.MaPhong)
                .Distinct()
                .ToListAsync();

            if (roomIds.Count == 0)
            {
                await transaction.RollbackAsync();
                return BadRequest(new
                {
                    message = "Không tìm thấy phòng của đơn đặt."
                });
            }

            decimal tienPhong = await _db.Set<ChiTietDatPhong>()
                .Where(x => x.MaDatPhong == id)
                .SumAsync(x => (decimal?)x.ThanhTien) ?? 0m;

            decimal tienDichVu = await _db.Set<SuDungDichVu>()
                .Where(x => x.MaDatPhong == id)
                .SumAsync(x => (decimal?)x.ThanhTien) ?? 0m;

            decimal tienDatCoc = await _db.Set<DatCoc>()
                .Where(x =>
                    x.MaDatPhong == id &&
                    (x.TrangThai == "Đã thanh toán" ||
                     x.TrangThai == "Thành công"))
                .SumAsync(x => (decimal?)x.SoTien) ?? 0m;

            int? accountId = AccountId();
            int? employeeId = null;

            if (accountId.HasValue)
            {
                employeeId = await _db.Set<NhanVien>()
                    .Where(x => x.MaTaiKhoan == accountId.Value)
                    .Select(x => (int?)x.MaNhanVien)
                    .FirstOrDefaultAsync();
            }

            var invoice = await _db.Set<HoaDon>()
                .FirstOrDefaultAsync(x => x.MaDatPhong == id);

            decimal giamGia = invoice?.GiamGia ?? 0m;

            decimal tongTien = Math.Max(
                0m,
                tienPhong + tienDichVu - giamGia
            );

            decimal daThanhToan = 0m;

            if (invoice != null)
            {
                daThanhToan = await _db.Set<ThanhToan>()
                    .Where(x =>
                        x.MaHoaDon == invoice.MaHoaDon &&
                        x.TrangThai == "Thành công")
                    .SumAsync(x => (decimal?)x.SoTien) ?? 0m;
            }

            decimal daThanhToanTongCong = tienDatCoc + daThanhToan;

            decimal conLai = Math.Max(
                0m,
                tongTien - daThanhToanTongCong
            );

            decimal soTienHoanLai = Math.Max(
                0m,
                daThanhToanTongCong - tongTien
            );

            string trangThaiHoaDon = conLai <= 0
                ? "Đã thanh toán"
                : (daThanhToanTongCong > 0
                    ? "Thanh toán một phần"
                    : "Chưa thanh toán");

            if (invoice == null)
            {
                invoice = new HoaDon
                {
                    MaDatPhong = id,
                    MaNhanVien = employeeId,
                    NgayLap = DateTime.Now,
                    TienPhong = tienPhong,
                    TienDichVu = tienDichVu,
                    TienDatCoc = tienDatCoc,
                    GiamGia = giamGia,
                    TongTien = tongTien,
                    SoTienConLai = conLai,
                    SoTienHoanLai = soTienHoanLai,
                    TrangThai = trangThaiHoaDon,
                    GhiChu = "Hóa đơn được tạo tự động khi khách trả phòng."
                };

                _db.Set<HoaDon>().Add(invoice);
            }
            else
            {
                invoice.MaNhanVien =
                    employeeId ?? invoice.MaNhanVien;

                invoice.TienPhong = tienPhong;
                invoice.TienDichVu = tienDichVu;
                invoice.TienDatCoc = tienDatCoc;
                invoice.TongTien = tongTien;
                invoice.SoTienConLai = conLai;
                invoice.SoTienHoanLai = soTienHoanLai;
                invoice.TrangThai = trangThaiHoaDon;
            }

            booking.TrangThai = "Đã trả phòng";

            await _db.Set<Phong>()
                .Where(x => roomIds.Contains(x.MaPhong))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.TrangThai, "Đang dọn"));

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                success = true,
                message = "Trả phòng thành công. Hóa đơn đã được tạo hoặc cập nhật.",
                invoiceId = invoice.MaHoaDon,
                bookingId = id,
                roomAmount = tienPhong,
                serviceAmount = tienDichVu,
                deposit = tienDatCoc,
                discount = giamGia,
                total = tongTien,
                remaining = conLai,
                refundDue = soTienHoanLai,
                invoiceStatus = trangThaiHoaDon
            });
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    private async Task<bool> HasActiveBooking(int roomId)
    {
        return await (
            from detail in _db.Set<ChiTietDatPhong>()
            join booking in _db.Set<DatPhong>()
                on detail.MaDatPhong equals booking.MaDatPhong
            where detail.MaPhong == roomId
                && booking.TrangThai == "Đã nhận phòng"
            select booking.MaDatPhong
        ).AnyAsync();
    }

    private async Task<bool> HasUpcomingBooking(int roomId)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);

        return await (
            from detail in _db.Set<ChiTietDatPhong>()
            join booking in _db.Set<DatPhong>()
                on detail.MaDatPhong equals booking.MaDatPhong
            where detail.MaPhong == roomId
                && (booking.TrangThai == "Chờ xác nhận"
                    || booking.TrangThai == "Đã xác nhận"
                    || booking.TrangThai == "Đã đặt cọc"
                    || booking.TrangThai == "Đã nhận phòng")
                && booking.NgayTraPhong > today
            select booking.MaDatPhong
        ).AnyAsync();
    }

    [HttpPost("operations/rooms/{id:int}/cleaned")]
    public async Task<IActionResult> MarkRoomCleaned(int id)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        if (await HasActiveBooking(id))
        {
            return BadRequest(new
            {
                message = "Không thể hoàn tất dọn phòng khi phòng vẫn có khách."
            });
        }

        int affected = await _db.Set<Phong>()
            .Where(x =>
                x.MaPhong == id &&
                x.TrangThai == "Đang dọn" &&
                !_db.Set<ChiTietDatPhong>()
                    .Any(ct =>
                        ct.MaPhong == x.MaPhong &&
                        _db.Set<DatPhong>().Any(dp =>
                            dp.MaDatPhong == ct.MaDatPhong &&
                            dp.TrangThai == "Đã nhận phòng")))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.TrangThai, "Trống"));

        if (affected == 0)
        {
            return BadRequest(new
            {
                message = "Không thể hoàn tất dọn. Phòng không ở trạng thái đang dọn hoặc vẫn có khách lưu trú."
            });
        }

        return Ok(new
        {
            success = true,
            message = "Đã hoàn tất vệ sinh. Phòng hiện đã sẵn sàng."
        });
    }

    [HttpPost("operations/rooms/{id:int}/maintenance")]
    public async Task<IActionResult> StartRoomMaintenance(int id)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        if (await HasActiveBooking(id))
        {
            return BadRequest(new
            {
                message = "Không thể bảo trì phòng đang có khách."
            });
        }

        if (await HasUpcomingBooking(id))
        {
            return BadRequest(new
            {
                message = "Phòng đã có lịch đặt trong tương lai. Không thể chuyển sang bảo trì."
            });
        }

        int affected = await _db.Set<Phong>()
            .Where(x =>
                x.MaPhong == id &&
                x.TrangThai == "Trống")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.TrangThai, "Bảo trì"));

        if (affected == 0)
        {
            return BadRequest(new
            {
                message = "Chỉ có thể đưa phòng đang trống vào bảo trì."
            });
        }

        return Ok(new
        {
            success = true,
            message = "Đã chuyển phòng sang trạng thái bảo trì."
        });
    }

    [HttpPost("operations/rooms/{id:int}/maintenance-complete")]
    public async Task<IActionResult> CompleteRoomMaintenance(int id)
    {
        if (!await ValidCsrf())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        if (await HasUpcomingBooking(id))
        {
            return BadRequest(new
            {
                message = "Phòng đang có lịch đặt chưa hoàn tất. Không thể đưa về trạng thái trống."
            });
        }

        int affected = await _db.Set<Phong>()
            .Where(x =>
                x.MaPhong == id &&
                x.TrangThai == "Bảo trì")
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.TrangThai, "Trống"));

        if (affected == 0)
        {
            return BadRequest(new
            {
                message = "Phòng không ở trạng thái bảo trì hoặc không tồn tại."
            });
        }

        return Ok(new
        {
            success = true,
            message = "Đã hoàn tất bảo trì. Phòng hiện đã sẵn sàng."
        });
    }
}
