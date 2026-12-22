using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
    /// <summary>Notes of the user about the prints: nobody else could give them back.</summary>
    public static class JobNotes
    {
        private sealed record JobNote(
            [property: JsonPropertyName("job_id")] string JobId,
            [property: JsonPropertyName("filename")] string Filename,
            [property: JsonPropertyName("timestamp")] double Timestamp,
            [property: JsonPropertyName("note")] string Text)
        {
            public bool IsAbout(PrintJob job) => new JobIdentity(JobId, Filename, Timestamp).IsStill(job.Identity);
        }

        private const string NotesFile = "job_notes.json";

        private static readonly JsonSerializerOptions FileFormat = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>Notes about the given jobs, by the key of the job.</summary>
        public static Dictionary<string, string> Find(IEnumerable<PrintJob> jobs)
        {
            var notesById = Load().ToLookup(note => note.JobId);
            var notes = new Dictionary<string, string>();
            foreach (var job in jobs)
            {
                if (notesById[job.JobId].FirstOrDefault(note => note.IsAbout(job)) is { } note) notes[job.Key] = note.Text;
            }
            return notes;
        }

        /// <summary>Replaces the note about a job. An empty text deletes it.</summary>
        public static void Save(PrintJob job, string text)
        {
            var notes = Load();
            notes.RemoveAll(note => note.IsAbout(job));
            if (!string.IsNullOrWhiteSpace(text)) notes.Add(new JobNote(job.JobId, job.Filename, job.Timestamp, text));
            Store(notes);
        }

        public static void Delete(IReadOnlyCollection<PrintJob> jobs)
        {
            var notes = Load();
            if (notes.RemoveAll(note => jobs.Any(note.IsAbout)) > 0) Store(notes);
        }

        private static void Store(List<JobNote> notes) =>
            UserData.Write(NotesFile, JsonSerializer.Serialize(notes, FileFormat));

        private static List<JobNote> Load() => UserData.ReadJson<List<JobNote>>(NotesFile) ?? new();
    }
}
