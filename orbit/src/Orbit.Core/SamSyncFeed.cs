// SAMSync's customers, as ORBIT last read them. In Azure this is SamSyncCustomers.cs (Orbit.Web), which reads the database ORBIT shares with SAMSync.
// On a PC there's no such database, so there's no feed and ORBIT shows its one sample customer.
using System.Collections.Generic;

public interface ISamSyncFeed
{
    // The latest read, ready to send to the pages: v (goes up with every read), at, ok, error, access and customers. Null until the first read has finished
    // Each customer's asked is the problems a case has been asked for, and access.asked whether ORBIT can read those. RaiseNew in OrbitStore.cs needs them too
    Dictionary<string, object> Latest { get; }
    // SAM Technical's last year or so, for Team Day only (TeamDay in OrbitStore.cs). Never sent with Latest. Null until it has been read. Each part is null when ORBIT can't read it:
    //   cases     their ServiceNow cases, open or not: [ServiceNow's id, the day it was opened, the day it was finished or ""]
    //   projects  each customer's first implementation: [customer, project, kind of work, consultant, the day it was booked for, finished?]
    //   orbit     the cases ORBIT raised, whichever group has them: [ServiceNow's id, customer, the problem it was raised for, the team that raised it, the same two days, when ORBIT found the problem, who knew first (us or customer)]
    //   withProjects   how many customers have an implementation at all, -1 when ORBIT can't read them. With none, "nobody new" would be wrong
    //   undated   how many customers have an implementation with no booked date, so nobody can say when they started
    Dictionary<string, object> Year { get; }
    // Reads again now, after ORBIT has changed something SAMSync shows
    void Read();
}
