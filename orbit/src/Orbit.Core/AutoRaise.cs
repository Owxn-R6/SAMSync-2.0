// Automatic raising: what an admin allows on the admin console's ServiceNow page (platform.servicenow_auto_raise, db/069), for one customer it covers.
// Off means there's none of these at all. ORBIT only reads the settings (AutoRaiseRules.cs in Orbit.Web), and OrbitStore.RaiseNew follows them.
using System;
using System.Collections.Generic;

public class AutoRules
{
    public string Account, Connection;     // SAMSync's id for the customer, and the ServiceNow connection their cases go on
    public DateTime Since;                 // only problems ORBIT found after this
    public bool Amber;                     // amber problems too, not only red
    public ICollection<string> Kinds = new string[0];   // the first half of a problem's key
    public int Readings, PerCustomer, PerDay;           // readings in a row that must show it, and the most in one UK day for this customer and for the connection
}
