using System.ComponentModel.DataAnnotations;

namespace Reserdine.Models;

public class CreateWalkInRequest
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(25)]
    public string Phone { get; set; } = "";

    [Required]
    public DateTime? Date { get; set; }

    [Required, MaxLength(20)]
    public string Time { get; set; } = string.Empty;

    [Range(1, 20)]
    public int Guests { get; set; }
}
