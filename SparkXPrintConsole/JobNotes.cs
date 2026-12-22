using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
    /// <summary>
    /// Notes of the user about the prints. The printer cannot give them back, so they stay in the profile of the user:
    /// a new version of the console, unzipped in another folder, still finds them.
    /// </summary>
    public static class JobNotes
    {
        private sealed record JobNote(
            [property: JsonPropertyName("job_id")] string JobId,
            [property: JsonPropertyName("filename")] string Filename,
            [property: JsonPropertyName("timestamp")] double Timestamp,
            [property: JsonPropertyName("note")] string Text)
        {
            public bool IsAbout(PrintJob job) => job.IsSameRecord(JobId, Filename, Timestamp);
        }

        private static readonly string NotesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SparkXPrintConsole", "job_notes.json");

        private static readonly JsonSerializerOptions FileFormat = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>Notes about the given jobs, by the ID of the job.</summary>
        public static Dictionary<string, string> Find(IEnumerable<PrintJob> jobs)
        {
            var jobsById = jobs.ToLookup(job => job.JobId);
            return Load()
                .Where(note => jobsById[note.JobId].Any(note.IsAbout))
                .DistinctBy(note => note.JobId)
                .ToDictionary(note => note.JobId, note => note.Text);
        }

        /// <summary>Replaces the note about a job. An empty text deletes it.</summary>
        public static void Save(PrintJob job, string text)
        {
            var notes = Load();
            notes.RemoveAll(note => note.IsAbout(job));
            if (!string.IsNullOrWhiteSpace(text)) notes.Add(new JobNote(job.JobId, job.Filename, job.Timestamp, text));

            Directory.CreateDirectory(Path.GetDirectoryName(NotesPath)!);
            SafeFile.WriteAllText(NotesPath, JsonSerializer.Serialize(notes, FileFormat));
        }

        private static List<JobNote> Load()
        {
            try
            {
                if (!File.Exists(NotesPath)) return new();
                return JsonSerializer.Deserialize<List<JobNote>>(File.ReadAllText(NotesPath)) ?? new();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Taking an unreadable file for an empty one would lose every note at the next save
                throw new InvalidDataException($"impossibile leggere {NotesPath}.", ex);
            }
        }
    }
}
