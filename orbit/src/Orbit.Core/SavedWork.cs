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
    // All or nothing. Throws if it couldn't be saved
    void Write(string json);
}

// Another copy of ORBIT saved something first, so this save was stopped rather than undoing theirs
public class SavedElsewhere : Exception { }

public class FileWork : ISavedWork
{
    readonly string file;
    public FileWork(string folder) { Directory.CreateDirectory(folder); file = Path.Combine(folder, "orbit-store.json"); }

    public List<string> Read()
    {
        var found = new List<string>();
        foreach (string f in new[] { file, file + ".bak" })
            if (File.Exists(f)) try { found.Add(File.ReadAllText(f, Encoding.UTF8)); } catch (IOException) { found.Add(""); }   // there, but can't be read
        return found;
    }

    public void Write(string json)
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