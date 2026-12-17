using System.ComponentModel.DataAnnotations;

namespace Reserdine.Models;

public class CreateReservationRequest
{
    [Required, MaxLength(50)]
    public string RestaurantId { get; set; } = string.Empty;

    [Required]
    public DateTime? Date { get; set; }

    [Required, MaxLength(20)]
    public string Time { get; set; } = string.Empty;

    [Range(1, 20)]
    public int Guests { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }
}
