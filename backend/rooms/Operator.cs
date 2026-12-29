using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CLSR.Rooms
{
    /// <summary>
    /// Commands for the person who runs the service, in the host's own shell with the service's own environment. They
    /// show names, counts and states. Only "export" writes a record, and only to a file the operator names.
    /// </summary>
    public static class Operator
    {
        private const string Usage = @"clsr-rooms                         start the service
clsr-rooms check                   read the configuration and the map, then stop
clsr-rooms status                  rooms' store, enrollment window and waiting records
clsr-rooms enroll open --rooms N --minutes M
clsr-rooms enroll close
clsr-rooms drain on|off            refuse new rooms while running games finish
clsr-rooms uploads                 every record that waits, failed or was saved
clsr-rooms uploads retry SESSION   try one failed or quarantined record again, same name and bytes
clsr-rooms uploads export SESSION FILE   write a staged record to a protected file by hand";

        public static int Run(string[] args, RoomOptions options)
        {
            var clock = new Clock();
            if (args[0] == "check")
            {
                var board = new GameBoard();
                Console.WriteLine($"profile     {options.Profile}\nrecording   {(options.Recording ? "on" : "off")}\nstore       {(options.Volatile ? "volatile: rooms end with the process" : "durable")}\nmap         {board.Version}\n" +
                    $"support     {(options.AiEnabled ? options.AiProvider : "off")}\norigins     {options.Origins.Count}\nenrollment  {(options.NeedsEnrollment ? "needed for every new room" : "not needed")}");
                return 0;
            }
            if (options.Volatile) { Console.Error.WriteLine("A volatile service has nothing on disk to manage."); return 2; }
            using var store = new SqliteStore(options.StorePath, new Secrets(options.DataKey), options.MaxStoreMegabytes, serve: false);
            switch (args)
            {
                case ["status"]:
                    EnrollmentWindow open = store.Enrollment;
                    Console.WriteLine($"store       {store.Problem ?? "ready"}\ndraining    {(store.Draining ? "yes" : "no")}\nenrollment  " +
                        (open != null && open.Remaining > 0 && open.Until > clock.Now ? $"{open.Remaining} rooms, {(open.Until - clock.Now) / 60000 + 1} minutes left" : "closed"));
                    foreach (var group in store.Uploads().GroupBy(u => u.Status)) Console.WriteLine($"records     {group.Count()} {group.Key}");
                    return store.Problem == null && store.Uploads().All(u => u.Status is Upload.Saved or Upload.Pending or Upload.Uploading) ? 0 : 1;
                case ["enroll", "open", "--rooms", var rooms, "--minutes", var minutes] when int.TryParse(rooms, out int n) && int.TryParse(minutes, out int m) && n is > 0 and <= 500 && m is > 0 and <= 1440:
                    store.Enrollment = new EnrollmentWindow { Until = clock.Now + m * 60_000L, Remaining = n };
                    Console.WriteLine($"Open for {n} rooms and {m} minutes. An older window is replaced.");
                    return 0;
                case ["enroll", "close"]:
                    store.Enrollment = null;
                    Console.WriteLine("Closed. Running games go on.");
                    return 0;
                case ["drain", "on" or "off"]:
                    store.Draining = args[1] == "on";
                    Console.WriteLine(store.Draining ? "No new rooms. Running games and uploads go on." : "New rooms are possible again.");
                    return 0;
                case ["uploads"]:
                    foreach (Upload u in store.Uploads())
                        Console.WriteLine($"{u.SessionId}  {u.Status,-11} {(u.Complete ? "complete" : "status only"),-11} {u.Length,9} bytes  tries {u.Attempts}  {u.LastError ?? ""}\n    {u.Key}");
                    return 0;
                case ["uploads", "retry", var session]:
                    bool found = store.Retry(session, clock.Now);
                    Console.WriteLine(found ? "Waiting for its next try." : "No unsaved record has this name.");
                    return found ? 0 : 1;
                case ["uploads", "export", var session, var file]:
                    byte[] bytes = store.Staged(session);
                    if (bytes == null) { Console.Error.WriteLine("No staged copy has this name. A saved record is only in the bucket."); return 1; }
                    var how = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                    if (!OperatingSystem.IsWindows()) how.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    using (var output = new FileStream(Path.GetFullPath(file), how)) output.Write(bytes);
                    Console.WriteLine($"Wrote {bytes.Length} bytes. The file holds private answers. The record itself is still waiting.");
                    return 0;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
    }
}
