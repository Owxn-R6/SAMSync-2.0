// Where ORBIT's saved work is kept. OrbitStore decides what is saved and who may change it; this only puts it somewhere safe and gives it back.
// On a PC it's a file (FileWork). Next to SAMSync in Azure it's their shared PostgreSQL database (PostgresWork.cs in Orbit.Web)
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public interface ISavedWork
{
    // Everything saved, newest first, with any spare copies after it. Empty means nothing has ever been saved.
    // CAREFUL: never answer empty because it couldn't be reached. ORBIT would start afresh over everybody's work. Throw instead
    List<string> Read();
    // All or nothing. Throws if it couldn't be saved. done: what people did, for the log
    void Write(string json, IList<Done> done = null);
    // True when Write keeps the log somewhere of its own. Otherwise OrbitStore keeps it with everything else
    bool KeepsLog { get; }
}

// One line for the log. Who: the person's ID in SAMSync or Microsoft, if they have one. CAREFUL: never put a key, a password or what was typed in here
// Score: a new health reading for ORBIT's own tables (IOwnedTables). NewsSeen: the newest What's New update the SAMSync person Who has seen.
// A Done with only one of those has no Action and makes no log line
public class Done { public string Who, Name, Action, What, Customer; public Paper Paper; public SharedChange Shared; public Score Score; public OwnChange Own; public string NewsSeen; }

// One customer's health for one UK day, by SAMSync account (orbit.account_metrics_daily, db/060). Value: the reading's own score, before their target, or null
// when it couldn't be scored. Health: what the pages show (TechHealth.Rescore's answer), as JSON. SourcePlatform: 'SnowAtlas' or 'SnowSLM' (defaults to SnowAtlas).
public class Score { public Guid Account; public DateTime Day; public int? Value; public string Health, SourcePlatform; }

// A customer's own target and window (rules), logo (logos) or SAM Intelligence month (service), for ORBIT's own tables (db/060), saved with the log line.
// Value: what was saved, as JSON, or null when it was cleared. Health: their reading scored with the new rules, so SAMSync shows the same score
public class OwnChange { public string Store, Value, Health; }

// Where ORBIT keeps, by SAMSync account, what it owns (db/060): next to SAMSync only. ReadOwned gives them back under each account's current name, as the pages
// key them: health { name: reading }, rules, logos, service { name: value } and history { name: [{ d, s }] }. Null when the tables aren't there yet, so the saved
// work is used as before. Also, when they can be read: packs { name: [review packs, newest first] }, looks { team: colours } and news { "samsync:<id>": update }
public interface IOwnedTables { Dictionary<string, object> ReadOwned(); }

// A finished document to file next to SAMSync's (a review pack), saved with the log line it belongs to. Filed: set by Write once it's there, so the page can say so honestly
// Kind, Summary and Points: the short entry it leaves in the customer's Sync activity log (issue #533), one per document, updated by each new version
public class Paper { public Guid Id; public int Version; public string Title, Html, Data, Kind, Summary, Points; public bool Filed; }

// One save next to SAMSync, for its shared tables (issue #24). Add: make the customer if SAMSync has nobody of that name. Null leaves SAMSync's value as it is; "" clears Am or Cjt.
// Plats: the customer's platforms, in ORBIT's words, as their products in shared.account_products
public class SharedChange { public bool Add; public bool? Managed; public string Sn, Am, Intel, Cjt, Align; public List<string> Plats; }

// SAMSync couldn't take a change (no customer or person of that name, or more than one), so nothing was saved. The message is for the person who tried
public class NotShared : Exception { public NotShared(string message) : base(message) { } }

// Another copy of ORBIT saved something first, so this save was stopped rather than undoing theirs
public class SavedElsewhere : Exception { }

public class FileWork : ISavedWork
{
    readonly string file;
    public bool KeepsLog { get { return false; } }
    public FileWork(string folder) { Directory.CreateDirectory(folder); file = Path.Combine(folder, "orbit-store.json"); }

    public List<string> Read()
    {
        var found = new List<string>();
        foreach (string f in new[] { file, file + ".bak" })
            if (File.Exists(f)) try { found.Add(File.ReadAllText(f, Encoding.UTF8)); } catch (IOException) { found.Add(""); }   // there, but can't be read
        return found;
    }

    public void Write(string json, IList<Done> done = null)
    {
        string tmp = file + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            byte[] b = new UTF8Encoding(false).GetBytes(json);
            fs.Write(b, 0, b.Length); fs.Flush(true);
        }
        if (File.Exists(file)) File.Replace(tmp, file, file + ".bak"); else File.Move(tmp, file);   // swapped in one go: never half a file
    }
}