// SAMSync's customers, as ORBIT last read them. In Azure this is SamSyncCustomers.cs (Orbit.Web), which reads the database ORBIT shares with SAMSync.
// On a PC there's no such database, so there's no feed and ORBIT shows its one sample customer.
using System.Collections.Generic;

public interface ISamSyncFeed
{
    // The latest read, ready to send to the pages: v (goes up with every read), at, ok, error, access and customers. Null until the first read has finished
    Dictionary<string, object> Latest { get; }
    // Reads again now, after ORBIT has changed something SAMSync shows
    void Read();
}
