using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AOGBogballeBridge
{
    internal static class AsAppliedGeoExporter
    {
        private const int Wgs84SrsId = 4326;
        private const string LayerName = "operational_log";
        private const string Wgs84Wkt = "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433],AXIS[\"Latitude\",NORTH],AXIS[\"Longitude\",EAST]]";
        private const string ExportDescription = "Operational GPS point log.";

        private static readonly IReadOnlyList<ExportField> Fields = CreateFields();

        public static int ExportCsvToShapefile(string csvPath, string shapefilePath)
        {
            List<ExportRecord> records = ReadRecords(csvPath);
            if (records.Count == 0)
                throw new InvalidDataException("The CSV contains no sample or event records with valid GPS coordinates.");

            string directory = Path.GetDirectoryName(Path.GetFullPath(shapefilePath))!;
            Directory.CreateDirectory(directory);
            string basePath = Path.Combine(directory, Path.GetFileNameWithoutExtension(shapefilePath));
            string stagingDirectory = Path.Combine(directory, $".aog-shapefile-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDirectory);
            try
            {
                string stagedBasePath = Path.Combine(stagingDirectory, Path.GetFileNameWithoutExtension(shapefilePath));
                WriteShapefile(stagedBasePath, records);
                foreach (string extension in new[] { ".shx", ".dbf", ".prj", ".cpg", ".txt", ".shp" })
                    File.Move(stagedBasePath + extension, basePath + extension, overwrite: true);
            }
            finally
            {
                Directory.Delete(stagingDirectory, recursive: true);
            }
            return records.Count;
        }

        public static int ExportCsvToGeoPackage(string csvPath, string geopackagePath)
        {
            List<ExportRecord> records = ReadRecords(csvPath);
            if (records.Count == 0)
                throw new InvalidDataException("The CSV contains no sample or event records with valid GPS coordinates.");

            string destinationPath = Path.GetFullPath(geopackagePath);
            string directory = Path.GetDirectoryName(destinationPath)!;
            Directory.CreateDirectory(directory);
            string stagedPath = Path.Combine(directory, $".aog-geopackage-{Guid.NewGuid():N}.gpkg");
            try
            {
                WriteGeoPackage(stagedPath, records);
                File.Move(stagedPath, destinationPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(stagedPath))
                    File.Delete(stagedPath);
            }
            return records.Count;
        }

        private static List<ExportRecord> ReadRecords(string csvPath)
        {
            using StreamReader reader = new(csvPath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            using IEnumerator<IReadOnlyList<string>> rows = ReadCsvRows(reader).GetEnumerator();
            if (!rows.MoveNext())
                throw new InvalidDataException("The selected file is empty.");

            Dictionary<string, int> columns = rows.Current
                .Select((name, index) => (name, index))
                .ToDictionary(item => item.name, item => item.index, StringComparer.OrdinalIgnoreCase);
            foreach (string required in new[] { "record_type", "gps_latitude_deg", "gps_longitude_deg" })
            {
                if (!columns.ContainsKey(required))
                    throw new InvalidDataException($"The selected CSV is missing the required '{required}' column.");
            }

            List<ExportRecord> records = new();
            while (rows.MoveNext())
            {
                IReadOnlyList<string> values = rows.Current;
                if (values.Count != columns.Count || !TryGet(values, columns, "record_type", out string recordType) ||
                    (recordType != "sample" && recordType != "event"))
                    continue;

                if (!TryGet(values, columns, "gps_longitude_deg", out string longitudeText) ||
                    !TryGet(values, columns, "gps_latitude_deg", out string latitudeText) ||
                    !double.TryParse(longitudeText, NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) ||
                    !double.TryParse(latitudeText, NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) ||
                    !double.IsFinite(longitude) || longitude is < -180 or > 180 ||
                    !double.IsFinite(latitude) || latitude is < -90 or > 90)
                    continue;

                string[] mappedValues = Fields.Select(field =>
                    columns.TryGetValue(field.CsvName, out int index) && index < values.Count ? values[index] : string.Empty).ToArray();
                records.Add(new ExportRecord(longitude, latitude, mappedValues));
            }

            return records;
        }

        private static bool TryGet(IReadOnlyList<string> values, IReadOnlyDictionary<string, int> columns, string name, out string value)
        {
            if (columns.TryGetValue(name, out int index) && index < values.Count)
            {
                value = values[index];
                return true;
            }

            value = string.Empty;
            return false;
        }

        private static IEnumerable<IReadOnlyList<string>> ReadCsvRows(TextReader reader)
        {
            List<string> fields = new();
            StringBuilder field = new();
            bool insideQuotes = false;
            int current;
            while ((current = reader.Read()) != -1)
            {
                char character = (char)current;
                if (insideQuotes)
                {
                    if (character == '"')
                    {
                        if (reader.Peek() == '"')
                        {
                            reader.Read();
                            field.Append('"');
                        }
                        else
                        {
                            insideQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(character);
                    }
                }
                else if (character == '"' && field.Length == 0)
                {
                    insideQuotes = true;
                }
                else if (character == ',')
                {
                    fields.Add(field.ToString());
                    field.Clear();
                }
                else if (character is '\r' or '\n')
                {
                    if (character == '\r' && reader.Peek() == '\n')
                        reader.Read();
                    fields.Add(field.ToString());
                    field.Clear();
                    yield return fields.ToArray();
                    fields.Clear();
                }
                else
                {
                    field.Append(character);
                }
            }

            if (insideQuotes)
                throw new InvalidDataException("The CSV contains an unterminated quoted field.");
            if (field.Length > 0 || fields.Count > 0)
            {
                fields.Add(field.ToString());
                yield return fields.ToArray();
            }
        }

        private static void WriteShapefile(string basePath, IReadOnlyList<ExportRecord> records)
        {
            double minX = records.Min(record => record.Longitude);
            double minY = records.Min(record => record.Latitude);
            double maxX = records.Max(record => record.Longitude);
            double maxY = records.Max(record => record.Latitude);
            int shapefileLengthWords = checked(50 + records.Count * 14);
            int indexLengthWords = checked(50 + records.Count * 4);

            using (FileStream shp = File.Create(basePath + ".shp"))
            using (FileStream shx = File.Create(basePath + ".shx"))
            {
                shp.Write(CreateShapeHeader(shapefileLengthWords, minX, minY, maxX, maxY));
                shx.Write(CreateShapeHeader(indexLengthWords, minX, minY, maxX, maxY));
                int offsetWords = 50;
                Span<byte> recordHeader = stackalloc byte[8];
                Span<byte> point = stackalloc byte[20];
                Span<byte> indexRecord = stackalloc byte[8];
                for (int i = 0; i < records.Count; i++)
                {
                    ExportRecord record = records[i];
                    BinaryPrimitives.WriteInt32BigEndian(recordHeader, i + 1);
                    BinaryPrimitives.WriteInt32BigEndian(recordHeader[4..], 10);
                    shp.Write(recordHeader);

                    BinaryPrimitives.WriteInt32LittleEndian(point, 1);
                    BinaryPrimitives.WriteDoubleLittleEndian(point[4..], record.Longitude);
                    BinaryPrimitives.WriteDoubleLittleEndian(point[12..], record.Latitude);
                    shp.Write(point);

                    BinaryPrimitives.WriteInt32BigEndian(indexRecord, offsetWords);
                    BinaryPrimitives.WriteInt32BigEndian(indexRecord[4..], 10);
                    shx.Write(indexRecord);
                    offsetWords += 14;
                }
            }

            WriteDbf(basePath + ".dbf", records);
            File.WriteAllText(basePath + ".prj", Wgs84Wkt, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.WriteAllText(basePath + ".cpg", "1252", Encoding.ASCII);
            File.WriteAllText(basePath + ".txt", ExportDescription + Environment.NewLine +
                "Coordinates and point geometry use WGS 84 / EPSG:4326." + Environment.NewLine,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private static byte[] CreateShapeHeader(int fileLengthWords, double minX, double minY, double maxX, double maxY)
        {
            byte[] header = new byte[100];
            BinaryPrimitives.WriteInt32BigEndian(header, 9994);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(24), fileLengthWords);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), 1000);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(32), 1);
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(36), minX);
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(44), minY);
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(52), maxX);
            BinaryPrimitives.WriteDoubleLittleEndian(header.AsSpan(60), maxY);
            return header;
        }

        private static void WriteDbf(string filePath, IReadOnlyList<ExportRecord> records)
        {
            int headerLength = checked(32 + Fields.Count * 32 + 1);
            int recordLength = checked(1 + Fields.Sum(field => field.Width));
            using FileStream stream = File.Create(filePath);
            using BinaryWriter writer = new(stream, Encoding.ASCII, leaveOpen: false);
            DateTime date = DateTime.UtcNow;
            writer.Write((byte)0x03);
            writer.Write((byte)(date.Year - 1900));
            writer.Write((byte)date.Month);
            writer.Write((byte)date.Day);
            writer.Write(records.Count);
            writer.Write((ushort)headerLength);
            writer.Write((ushort)recordLength);
            writer.Write(new byte[20]);

            foreach (ExportField field in Fields)
            {
                byte[] descriptor = new byte[32];
                Encoding.ASCII.GetBytes(field.DbfName).CopyTo(descriptor, 0);
                descriptor[11] = (byte)(field.SqlType == SqliteValueType.Text ? 'C' : 'N');
                descriptor[16] = checked((byte)field.Width);
                descriptor[17] = checked((byte)field.Decimals);
                writer.Write(descriptor);
            }
            writer.Write((byte)0x0D);

            Encoding latin1 = Encoding.Latin1;
            foreach (ExportRecord record in records)
            {
                writer.Write((byte)0x20);
                for (int i = 0; i < Fields.Count; i++)
                {
                    ExportField field = Fields[i];
                    string value = record.Values[i];
                    string formatted = field.SqlType == SqliteValueType.Text
                        ? value
                        : FormatDbfNumber(value, field.Decimals);
                    byte[] content = latin1.GetBytes(formatted);
                    if (content.Length > field.Width)
                    {
                        if (field.SqlType != SqliteValueType.Text)
                            content = Array.Empty<byte>();
                        else
                            content = content.AsSpan(0, field.Width).ToArray();
                    }
                    int padding = field.Width - content.Length;
                    if (field.SqlType != SqliteValueType.Text)
                        writer.Write(Enumerable.Repeat((byte)' ', padding).ToArray());
                    writer.Write(content);
                    if (field.SqlType == SqliteValueType.Text)
                        writer.Write(Enumerable.Repeat((byte)' ', padding).ToArray());
                }
            }
            writer.Write((byte)0x1A);
        }

        private static string FormatDbfNumber(string value, int decimals)
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
                return string.Empty;

            string format = decimals == 0 ? "0" : "0." + new string('0', decimals);
            return number.ToString(format, CultureInfo.InvariantCulture);
        }

        private static void WriteGeoPackage(string filePath, IReadOnlyList<ExportRecord> records)
        {
            IntPtr database = IntPtr.Zero;
            int result = WindowsSqlite.sqlite3_open_v2(filePath, out database, 0x00000002 | 0x00000004, IntPtr.Zero);
            if (result != 0)
            {
                string error = database == IntPtr.Zero ? "SQLite could not open the output file." : ReadSqliteError(database);
                if (database != IntPtr.Zero)
                    WindowsSqlite.sqlite3_close(database);
                throw new IOException($"Could not create GeoPackage: {error}");
            }

            try
            {
                ExecuteSql(database, $"PRAGMA application_id=1196444487; PRAGMA user_version=10300;" +
                    "CREATE TABLE gpkg_spatial_ref_sys (srs_name TEXT NOT NULL, srs_id INTEGER NOT NULL PRIMARY KEY, organization TEXT NOT NULL, organization_coordsys_id INTEGER NOT NULL, definition TEXT NOT NULL, description TEXT);" +
                    "CREATE TABLE gpkg_contents (table_name TEXT NOT NULL PRIMARY KEY, data_type TEXT NOT NULL, identifier TEXT UNIQUE, description TEXT DEFAULT '', last_change DATETIME NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')), min_x DOUBLE, min_y DOUBLE, max_x DOUBLE, max_y DOUBLE, srs_id INTEGER, FOREIGN KEY (srs_id) REFERENCES gpkg_spatial_ref_sys(srs_id));" +
                    "CREATE TABLE gpkg_geometry_columns (table_name TEXT NOT NULL, column_name TEXT NOT NULL, geometry_type_name TEXT NOT NULL, srs_id INTEGER NOT NULL, z TINYINT NOT NULL, m TINYINT NOT NULL, PRIMARY KEY (table_name,column_name), FOREIGN KEY (srs_id) REFERENCES gpkg_spatial_ref_sys(srs_id), FOREIGN KEY (table_name) REFERENCES gpkg_contents(table_name));" +
                    $"INSERT INTO gpkg_spatial_ref_sys VALUES ('Undefined Cartesian',-1,'NONE',-1,'undefined','');" +
                    $"INSERT INTO gpkg_spatial_ref_sys VALUES ('Undefined Geographic',0,'NONE',0,'undefined','');" +
                    $"INSERT INTO gpkg_spatial_ref_sys VALUES ('WGS 84 geodetic',4326,'EPSG',4326,'{SqlEscape(Wgs84Wkt)}','longitude/latitude coordinates in decimal degrees');" +
                    CreateFeatureTableSql() +
                    $"INSERT INTO gpkg_contents (table_name,data_type,identifier,description,srs_id) VALUES ('{LayerName}','features','Operational log','{SqlEscape(ExportDescription)}',4326);" +
                    $"INSERT INTO gpkg_geometry_columns VALUES ('{LayerName}','geom','POINT',4326,0,0);");

                StringBuilder batch = new("BEGIN IMMEDIATE;");
                int batchCount = 0;
                foreach (ExportRecord record in records)
                {
                    batch.Append(CreateInsertSql(record));
                    if (++batchCount == 256)
                    {
                        batch.Append("COMMIT;");
                        ExecuteSql(database, batch.ToString());
                        batch.Clear().Append("BEGIN IMMEDIATE;");
                        batchCount = 0;
                    }
                }
                if (batchCount > 0)
                {
                    batch.Append("COMMIT;");
                    ExecuteSql(database, batch.ToString());
                }
            }
            catch
            {
                try { ExecuteSql(database, "ROLLBACK;"); } catch (IOException) { }
                throw;
            }
            finally
            {
                int closeResult = WindowsSqlite.sqlite3_close(database);
                if (closeResult != 0)
                    throw new IOException($"Could not close the GeoPackage database (SQLite error {closeResult}).");
            }
        }

        private static string CreateFeatureTableSql()
        {
            StringBuilder sql = new($"CREATE TABLE \"{LayerName}\" (fid INTEGER PRIMARY KEY AUTOINCREMENT, geom POINT NOT NULL");
            foreach (ExportField field in Fields)
                sql.Append(",\"").Append(field.CsvName).Append("\" ").Append(field.SqlType switch
                {
                    SqliteValueType.Text => "TEXT",
                    SqliteValueType.Integer => "INTEGER",
                    _ => "REAL"
                });
            sql.Append(");");
            return sql.ToString();
        }

        private static string CreateInsertSql(ExportRecord record)
        {
            StringBuilder sql = new($"INSERT INTO \"{LayerName}\" (geom");
            foreach (ExportField field in Fields)
                sql.Append(",\"").Append(field.CsvName).Append('"');
            sql.Append(") VALUES (X'").Append(Convert.ToHexString(CreateGeoPackagePoint(record.Longitude, record.Latitude))).Append('\'');
            for (int i = 0; i < Fields.Count; i++)
                sql.Append(',').Append(ToSqlValue(Fields[i], record.Values[i]));
            sql.Append(");");
            return sql.ToString();
        }

        private static string ToSqlValue(ExportField field, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "NULL";
            if (field.SqlType == SqliteValueType.Text)
                return $"'{SqlEscape(value)}'";
            if (field.SqlType == SqliteValueType.Integer)
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer)
                    ? integer.ToString(CultureInfo.InvariantCulture)
                    : "NULL";
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                ? number.ToString("R", CultureInfo.InvariantCulture)
                : "NULL";
        }

        private static byte[] CreateGeoPackagePoint(double longitude, double latitude)
        {
            byte[] bytes = new byte[29];
            bytes[0] = (byte)'G';
            bytes[1] = (byte)'P';
            bytes[2] = 0;
            bytes[3] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), Wgs84SrsId);
            bytes[8] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(9), 1);
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(13), longitude);
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(21), latitude);
            return bytes;
        }

        private static void ExecuteSql(IntPtr database, string sql)
        {
            int result = WindowsSqlite.sqlite3_exec(database, sql, IntPtr.Zero, IntPtr.Zero, out IntPtr errorPointer);
            if (result == 0)
                return;

            string error = errorPointer == IntPtr.Zero ? ReadSqliteError(database) : Marshal.PtrToStringUTF8(errorPointer) ?? "Unknown SQLite error.";
            if (errorPointer != IntPtr.Zero)
                WindowsSqlite.sqlite3_free(errorPointer);
            throw new IOException($"GeoPackage export failed: {error}");
        }

        private static string ReadSqliteError(IntPtr database) =>
            Marshal.PtrToStringUTF8(WindowsSqlite.sqlite3_errmsg(database)) ?? "Unknown SQLite error.";

        private static string SqlEscape(string value) => value.Replace("'", "''", StringComparison.Ordinal);

        private static IReadOnlyList<ExportField> CreateFields()
        {
            List<ExportField> fields = new()
            {
                Text("record_type", "REC_TYPE", 8), Text("timestamp_utc", "TIME_UTC", 28),
                Number("gps_latitude_deg", "LAT", 20, 10), Number("gps_longitude_deg", "LON", 20, 10),
                Number("toolbar_latitude_deg", "TOOL_LAT", 20, 10), Number("toolbar_longitude_deg", "TOOL_LON", 20, 10),
                Number("heading_deg", "HEAD_DEG", 10, 2), Number("machine_width_m", "WIDTH_M", 12, 3),
                Number("speed_kmh", "SPEED_KMH", 10, 1), Integer("section_count", "SEC_CNT", 4),
                Number("requested_target_rate_kg_ha", "TARG_KGHA", 14, 2),
                Number("calibrator_set_rate_readback_kg_ha", "CAL_KGHA", 14, 2),
                Text("calibrator_readback_utc", "CAL_TIME", 28),
                Number("calibrator_readback_age_seconds", "CAL_AGE", 10, 1),
                Text("source_shapefile", "SRC_SHP", 80), Text("source_field", "SRC_FIELD", 32)
            };

            for (int i = 1; i <= 8; i++)
                fields.Add(Text($"section_{i}_on", $"S{i}_ON", 3));
            for (int i = 1; i <= 8; i++)
                fields.Add(Number($"section_{i}_target_rate_kg_ha", $"S{i}_KGHA", 14, 2));
            fields.Add(Text("note", "NOTE", 64));
            return fields;
        }

        private static ExportField Text(string csvName, string dbfName, int width) =>
            new(csvName, dbfName, SqliteValueType.Text, width, 0);

        private static ExportField Number(string csvName, string dbfName, int width, int decimals) =>
            new(csvName, dbfName, SqliteValueType.Real, width, decimals);

        private static ExportField Integer(string csvName, string dbfName, int width) =>
            new(csvName, dbfName, SqliteValueType.Integer, width, 0);

        private sealed record ExportRecord(double Longitude, double Latitude, string[] Values);
        private sealed record ExportField(string CsvName, string DbfName, SqliteValueType SqlType, int Width, int Decimals);
        private enum SqliteValueType { Text, Real, Integer }

        private static class WindowsSqlite
        {
            [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
            internal static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr database, int flags, IntPtr vfs);

            [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_exec", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
            internal static extern int sqlite3_exec(IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr callbackArgument, out IntPtr errorMessage);

            [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_errmsg", CallingConvention = CallingConvention.Cdecl)]
            internal static extern IntPtr sqlite3_errmsg(IntPtr database);

            [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_free", CallingConvention = CallingConvention.Cdecl)]
            internal static extern void sqlite3_free(IntPtr memory);

            [DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int sqlite3_close(IntPtr database);
        }
    }
}