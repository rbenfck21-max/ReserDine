namespace Reserdine.Models;

public class Reservation
{
    public int Id { get; set; }
    public string Reference { get; set; } = "";
    public string Restaurant { get; set; } = "";
    public string RestaurantId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Date { get; set; } = "";
    public string Time { get; set; } = "";
    public int Guests { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = "Pending";
    public string Table { get; set; } = "Assign table";
    public bool IsWalkIn { get; set; }
}
