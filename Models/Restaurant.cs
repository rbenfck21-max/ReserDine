namespace Reserdine.Models;

public class Restaurant
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Cuisine { get; set; } = "";
    public string Area { get; set; } = "";
    public string Hours { get; set; } = "";
    public string Tables { get; set; } = "";
    public int? AvailableTables { get; set; }
    public decimal Rating { get; set; }
    public string Image { get; set; } = "";
    public string Badge { get; set; } = "";
    public bool IsAvailable { get; set; }
}
