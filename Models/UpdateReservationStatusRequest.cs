using System.ComponentModel.DataAnnotations;

namespace Reserdine.Models;

public class UpdateReservationStatusRequest
{
    [Required, MaxLength(20)]
    public string Status { get; set; } = string.Empty;
}
