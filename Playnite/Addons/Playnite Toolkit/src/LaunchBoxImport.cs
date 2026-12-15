using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Xml;

namespace PlayniteToolkit
{
    /// <summary>Turns LaunchBox's Metadata.zip into the small database file the LaunchBox source reads. No Playnite here.</summary>
    internal static class LaunchBoxImport
    {
        private class CountingStream : Stream
        {
            private readonly Stream inner;
            public long Position2;

            public CountingStream(Stream inner)
            {
                this.inner = inner;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var n = inner.Read(buffer, offset, count);
                Position2 += n;
                return n;
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return inner.Length; } }
            public override long Position { get { return Position2; } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
        }

        /// <summary>Reads one element's children into a dictionary, leaving the reader on whatever follows the element.</summary>
        private static Dictionary<string, string> Fields(XmlReader reader, string[] wanted)
        {
            var fields = new Dictionary<string, string>();
            if (reader.IsEmptyElement)
            {
                reader.Read();
                return fields;
            }

            var depth = reader.Depth;
            reader.Read();
            while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1)
                {
                    var key = reader.Name;
                    if (Array.IndexOf(wanted, key) >= 0)
                    {
                        fields[key] = reader.ReadElementContentAsString();
                    }
                    else
                    {
                        reader.Skip();
                    }
                }
                else
                {
                    reader.Read();
                }
            }

            reader.Read(); // past the closing tag
            return fields;
        }

        private static string Get(Dictionary<string, string> fields, string key)
        {
            string value;
            return fields.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
        }

        /// <summary>Builds a new database file from the Metadata.xml stream. Returns the number of games and pictures; throws if it doesn't look right.</summary>
        public static int[] Build(Stream xml, long length, string dbPath, Action<string, double> report, CancellationToken cancel)
        {
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }

            var games = 0;
            var images = 0;
            {
                using (var db = new SqliteReader(dbPath, true))
                {
                    db.Execute("PRAGMA journal_mode = OFF");
                    db.Execute("PRAGMA synchronous = OFF");
                    db.Execute("CREATE TABLE Games (DatabaseID INTEGER PRIMARY KEY NOT NULL, Name TEXT, Platform TEXT, Aliases TEXT)");
                    db.Execute("CREATE TABLE GameImages (DatabaseID INTEGER NOT NULL, FileName TEXT, Type TEXT, Region TEXT)");
                    db.Execute("CREATE TABLE Alt (DatabaseID INTEGER NOT NULL, Name TEXT)");
                    db.Execute("BEGIN");
                    var addGame = db.Prepare("INSERT OR REPLACE INTO Games (DatabaseID, Name, Platform) VALUES (?1, ?2, ?3)");
                    var addImage = db.Prepare("INSERT INTO GameImages (DatabaseID, FileName, Type, Region) VALUES (?1, ?2, ?3, ?4)");
                    var addAlt = db.Prepare("INSERT INTO Alt (DatabaseID, Name) VALUES (?1, ?2)");
                    try
                    {
                        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, CheckCharacters = false, IgnoreWhitespace = true };
                        using (var counted = new CountingStream(xml))
                        using (var reader = XmlReader.Create(counted, settings))
                        {
                            reader.MoveToContent();
                            reader.Read();
                            var total = Math.Max(1, length);
                            var tick = 0;
                            while (!reader.EOF)
                            {
                                if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1)
                                {
                                    reader.Read();
                                    continue;
                                }

                                if ((++tick & 0x3FFF) == 0)
                                {
                                    cancel.ThrowIfCancellationRequested();
                                    report("Reading the database... " + games.ToString("N0") + " games", 15 + 80.0 * counted.Position2 / total);
                                }

                                var tag = reader.Name;
                                long id;
                                if (tag == "Game")
                                {
                                    var f = Fields(reader, new[] { "DatabaseID", "Name", "Title", "Platform" });
                                    var name = Get(f, "Name") ?? Get(f, "Title");
                                    if (long.TryParse(Get(f, "DatabaseID"), out id) && name != null)
                                    {
                                        db.Run(addGame, id, name, Get(f, "Platform"));
                                        games++;
                                    }
                                }
                                else if (tag == "GameImage")
                                {
                                    var f = Fields(reader, new[] { "DatabaseID", "FileName", "Type", "Region" });
                                    var file = Get(f, "FileName");
                                    if (long.TryParse(Get(f, "DatabaseID"), out id) && file != null)
                                    {
                                        db.Run(addImage, id, file, Get(f, "Type"), Get(f, "Region"));
                                        images++;
                                    }
                                }
                                else if (tag == "GameAlternateName")
                                {
                                    var f = Fields(reader, new[] { "DatabaseID", "AlternateName" });
                                    var alt = Get(f, "AlternateName");
                                    if (long.TryParse(Get(f, "DatabaseID"), out id) && alt != null)
                                    {
                                        db.Run(addAlt, id, alt);
                                    }
                                }
                                else
                                {
                                    reader.Skip();
                                }
                            }
                        }
                    }
                    finally
                    {
                        db.Finish(addGame);
                        db.Finish(addImage);
                        db.Finish(addAlt);
                    }

                    if (games < 20000 || images < 50000)
                    {
                        throw new Exception("The download doesn't look like the LaunchBox database (" + games + " games, " + images + " pictures).");
                    }

                    report("Making it searchable...", 96);
                    db.Execute("CREATE INDEX AltByGame ON Alt (DatabaseID)");
                    db.Execute("UPDATE Games SET Aliases = (SELECT group_concat(Name, ';') FROM Alt WHERE Alt.DatabaseID = Games.DatabaseID)");
                    db.Execute("DROP TABLE Alt");
                    db.Execute("CREATE INDEX ImagesByGame ON GameImages (DatabaseID)");
                    db.Execute("COMMIT");
                }
            }

            return new[] { games, images };
        }
    }
}
