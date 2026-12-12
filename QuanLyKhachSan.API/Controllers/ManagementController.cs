using System.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuanLyKhachSan.API.Data;
using QuanLyKhachSan.API.Data.Entities;

namespace QuanLyKhachSan.API.Controllers;

public class UpdateRoomStatusDto
{
    public string Status { get; set; } = "";
}

public class UpdateBookingStatusDto
{
    public string Status { get; set; } = "";
}

public class ExtendStayDto
{
    public DateOnly NewCheckOut { get; set; }
    public bool Confirm { get; set; }
    public decimal? ExpectedAdditionalAmount { get; set; }
    public DateOnly? ExpectedOldCheckOut { get; set; }
}

[ApiController]
[Route("api/management")]
[Authorize(Roles = "Admin,Staff")]
public class ManagementController : ControllerBase
{
    private readonly HotelDbContext _db;
    private readonly IAntiforgery _antiforgery;

    public ManagementController(
        HotelDbContext db,
        IAntiforgery antiforgery)
    {
        _db = db;
        _antiforgery = antiforgery;
    }

    private async Task<bool> ValidToken()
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

    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary()
    {
        var totalRooms = await _db.Set<Phong>()
            .CountAsync();

        var availableRooms = await _db.Set<Phong>()
            .CountAsync(x => x.TrangThai == "Trống");

        var pendingBookings = await _db.Set<DatPhong>()
            .CountAsync(x => x.TrangThai == "Chờ xác nhận");

        var totalCustomers = await _db.Set<KhachHang>()
            .CountAsync();

        return Ok(new
        {
            totalRooms,
            availableRooms,
            pendingBookings,
            totalCustomers
        });
    }

    [HttpGet("rooms")]
    public async Task<IActionResult> GetRooms()
    {
        var rooms = await (
            from room in _db.Set<Phong>()
            join type in _db.Set<LoaiPhong>()
                on room.MaLoaiPhong equals type.MaLoaiPhong
            orderby room.Tang, room.SoPhong
            select new
            {
                number = room.SoPhong,
                id = room.MaPhong,
                floor = room.Tang ?? 0,
                status = room.TrangThai,
                roomType = type.TenLoaiPhong
            }
        ).AsNoTracking().ToListAsync();

        return Ok(new { rooms });
    }

    [HttpPut("rooms/{id:int}/status")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> UpdateRoomStatus(
        int id,
        [FromBody] UpdateRoomStatusDto dto)
    {
        if (!await ValidToken())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        string[] valid =
        {
            "Trống",
            "Đang sử dụng",
            "Đang dọn",
            "Bảo trì",
            "Ngừng hoạt động"
        };

        if (!valid.Contains(dto.Status))
        {
            return BadRequest(new
            {
                message = "Trạng thái phòng không hợp lệ."
            });
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        var blockedRooms =
            from detail in _db.Set<ChiTietDatPhong>()
            join booking in _db.Set<DatPhong>()
                on detail.MaDatPhong equals booking.MaDatPhong
            where booking.TrangThai == "Chờ xác nhận" ||
                  booking.TrangThai == "Đã xác nhận" ||
                  booking.TrangThai == "Đã đặt cọc" ||
                  booking.TrangThai == "Đã nhận phòng"
            where booking.NgayTraPhong > today
            select detail.MaPhong;

        var query = _db.Set<Phong>()
            .Where(x => x.MaPhong == id);

        if (dto.Status is "Bảo trì" or "Ngừng hoạt động")
        {
            query = query.Where(x =>
                !blockedRooms.Contains(x.MaPhong));
        }

        int affected = await query.ExecuteUpdateAsync(
            setters => setters.SetProperty(
                x => x.TrangThai,
                dto.Status));

        if (affected == 0)
        {
            return BadRequest(new
            {
                message = "Không thể cập nhật phòng do có đặt phòng hoặc phòng không tồn tại."
            });
        }

        return Ok(new
        {
            success = true,
            message = "Đã cập nhật trạng thái phòng."
        });
    }

    [HttpGet("bookings")]
    public async Task<IActionResult> GetBookings()
    {
        var bookings = await (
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
                customer = customer.HoTen,
                roomType = type.TenLoaiPhong,
                roomNumber = room.SoPhong,
                checkIn = booking.NgayNhanPhong,
                checkOut = booking.NgayTraPhong,
                status = booking.TrangThai,
                total = detail.ThanhTien
            }
        ).AsNoTracking().ToListAsync();

        return Ok(new { bookings });
    }

    [HttpPut("bookings/{id:int}/status")]
    public async Task<IActionResult> UpdateBookingStatus(
        int id,
        [FromBody] UpdateBookingStatusDto dto)
    {
        if (!await ValidToken())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        if (dto.Status != "Đã xác nhận" &&
            dto.Status != "Đã hủy")
        {
            return BadRequest(new
            {
                message = "Trang này chỉ hỗ trợ xác nhận hoặc hủy đơn chờ duyệt."
            });
        }

        var today = DateOnly.FromDateTime(DateTime.Today);

        var query = _db.Set<DatPhong>()
            .Where(x =>
                x.MaDatPhong == id &&
                x.TrangThai == "Chờ xác nhận" &&
                x.NgayNhanPhong >= today);

        int affected;

        if (dto.Status == "Đã xác nhận")
        {
            affected = await query.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(
                        x => x.TrangThai,
                        "Đã xác nhận")
                    .SetProperty(
                        x => x.NgayXacNhan,
                        DateTime.Now));
        }
        else
        {
            affected = await query.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(
                        x => x.TrangThai,
                        "Đã hủy")
                    .SetProperty(
                        x => x.LyDoHuy,
                        "Nhân viên hủy đơn"));
        }

        if (affected == 0)
        {
            return BadRequest(new
            {
                message = "Đơn không còn ở trạng thái chờ xác nhận."
            });
        }

        return Ok(new
        {
            success = true,
            message = "Đã cập nhật trạng thái đặt phòng."
        });
    }

    [HttpPost("bookings/{id:int}/extend")]
    public async Task<IActionResult> ExtendStay(
        int id,
        [FromBody] ExtendStayDto dto)
    {
        if (!await ValidToken())
        {
            return BadRequest(new
            {
                message = "Mã bảo vệ không hợp lệ."
            });
        }

        if (dto == null || dto.NewCheckOut == default)
        {
            return BadRequest(new
            {
                message = "Vui lòng chọn ngày trả phòng mới."
            });
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable);

        try
        {
            var booking = await _db.Set<DatPhong>()
                .FirstOrDefaultAsync(x =>
                    x.MaDatPhong == id);

            if (booking == null)
            {
                return NotFound(new
                {
                    message = "Không tìm thấy đơn đặt phòng."
                });
            }

            if (booking.TrangThai != "Đã nhận phòng")
            {
                return BadRequest(new
                {
                    message = "Chỉ được gia hạn đơn đang lưu trú."
                });
            }

            var today = DateOnly.FromDateTime(DateTime.Today);
            var oldCheckOut = booking.NgayTraPhong;

            if (oldCheckOut < today)
            {
                return BadRequest(new
                {
                    message = "Đơn đã quá ngày trả phòng. Cần xử lý đơn quá hạn trước."
                });
            }

            if (dto.NewCheckOut <= oldCheckOut ||
                dto.NewCheckOut <= today)
            {
                return BadRequest(new
                {
                    message = "Ngày trả mới phải sau ngày trả hiện tại."
                });
            }

            int totalNights =
                dto.NewCheckOut.DayNumber -
                booking.NgayNhanPhong.DayNumber;

            if (totalNights > 30)
            {
                return BadRequest(new
                {
                    message = "Tổng thời gian lưu trú không được vượt quá 30 đêm."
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
                    message = "Đơn đang có yêu cầu hủy chưa xử lý."
                });
            }

            bool hasInvoice = await _db.Set<HoaDon>()
                .AnyAsync(x => x.MaDatPhong == id);

            if (hasInvoice)
            {
                return BadRequest(new
                {
                    message = "Đơn đã lập hóa đơn, không thể gia hạn."
                });
            }

            var details = await _db.Set<ChiTietDatPhong>()
                .Where(x => x.MaDatPhong == id)
                .ToListAsync();

            if (details.Count == 0)
            {
                return BadRequest(new
                {
                    message = "Không tìm thấy thông tin phòng."
                });
            }

            var roomIds = details
                .Select(x => x.MaPhong)
                .Distinct()
                .ToList();

            bool invalidRoom = await _db.Set<Phong>()
                .AnyAsync(x =>
                    roomIds.Contains(x.MaPhong) &&
                    x.TrangThai != "Đang sử dụng");

            if (invalidRoom)
            {
                return BadRequest(new
                {
                    message = "Trạng thái phòng không phù hợp để gia hạn."
                });
            }

            var activeStatuses = new[]
            {
                "Chờ xác nhận",
                "Đã xác nhận",
                "Đã đặt cọc",
                "Đã nhận phòng"
            };

            bool hasOverlap = await (
                from detail in _db.Set<ChiTietDatPhong>()
                join other in _db.Set<DatPhong>()
                    on detail.MaDatPhong equals other.MaDatPhong
                where roomIds.Contains(detail.MaPhong)
                    && other.MaDatPhong != id
                    && activeStatuses.Contains(other.TrangThai)
                    && (
                        other.TrangThai == "Đã nhận phòng" ||
                        (
                            other.NgayNhanPhong < dto.NewCheckOut &&
                            other.NgayTraPhong > oldCheckOut
                        )
                    )
                select other.MaDatPhong
            ).AnyAsync();

            if (hasOverlap)
            {
                return Conflict(new
                {
                    message = "Phòng đã có lịch đặt khác trong thời gian gia hạn."
                });
            }

            int extraNights =
                dto.NewCheckOut.DayNumber -
                oldCheckOut.DayNumber;

            decimal additionalAmount = details.Sum(
                x => x.DonGia * extraNights);

            decimal newTotal =
                details.Sum(x => x.ThanhTien) +
                additionalAmount;

            // Xem trước chi phí gia hạn
            if (!dto.Confirm)
            {
                return Ok(new
                {
                    success = true,
                    oldCheckOut,
                    newCheckOut = dto.NewCheckOut,
                    extraNights,
                    additionalAmount,
                    newTotal
                });
            }

            // Kiểm tra dữ liệu chưa thay đổi kể từ lúc xem trước
            if (dto.ExpectedOldCheckOut != oldCheckOut ||
                dto.ExpectedAdditionalAmount != additionalAmount)
            {
                return Conflict(new
                {
                    message = "Thông tin đơn đã thay đổi. Vui lòng kiểm tra lại chi phí."
                });
            }

            foreach (var detail in details)
            {
                detail.SoDem += extraNights;
                detail.ThanhTien +=
                    detail.DonGia * extraNights;
            }

            booking.NgayTraPhong = dto.NewCheckOut;

            string note =
                $"Gia hạn {extraNights} đêm, " +
                $"trả phòng {dto.NewCheckOut:dd/MM/yyyy}, " +
                $"phát sinh {additionalAmount:N0} đồng.";

            string updatedNote =
                string.IsNullOrWhiteSpace(booking.GhiChu)
                    ? note
                    : booking.GhiChu + " | " + note;

            if (updatedNote.Length > 500)
            {
                return BadRequest(new
                {
                    message = "Ghi chú đơn đã đầy. Cần xử lý ghi chú trước khi gia hạn."
                });
            }

            booking.GhiChu = updatedNote;

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                success = true,
                message = "Gia hạn lưu trú thành công.",
                bookingId = id,
                oldCheckOut,
                newCheckOut = dto.NewCheckOut,
                extraNights,
                additionalAmount,
                newTotal
            });
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

}
