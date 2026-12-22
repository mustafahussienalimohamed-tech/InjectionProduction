namespace Injection;

public static class Catalog
{
    // Old databases had exactly five injection machines priced by the Prices array.
    public static void Migrate(Database db)
    {
        if (db.Departments.Count == 0) db.Departments.Add(new Department { Id = 1, Name = "الحقن", Unit = "جوز" });
        if (db.Machines.Count == 0)
            for (var i = 1; i <= 5; i++)
                db.Machines.Add(new Machine { Id = i, Name = "ماكينة " + i, Department = 1, Price = i <= db.Prices.Length ? db.Prices[i - 1] : 0 });
    }

    public static Machine? Usable(Database db, int id)
    {
        var m = db.Machines.FirstOrDefault(x => x.Id == id);
        return m is { Active: true } && db.Departments.Any(d => d.Id == m.Department && d.Active) ? m : null;
    }
}
