using backend.Data;
using backend.Security;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Electron chạy backend dưới tài khoản người dùng thông thường. Không ghi vào
// Windows Event Log vì provider này có thể bị từ chối quyền và làm chậm startup.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var jwtKey = Environment.GetEnvironmentVariable("JWT_KEY")
    ?? "APP2026_SECRET_KEY_LOGIN_JWT_123456789";

var postgresConnectionString = Environment.GetEnvironmentVariable("DATABASE_URL")
    ?? Environment.GetEnvironmentVariable("SUPABASE_CONNECTION_STRING");
if (!string.IsNullOrWhiteSpace(postgresConnectionString)
    && (postgresConnectionString.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
        || postgresConnectionString.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)))
{
    var databaseUri = new Uri(postgresConnectionString);
    var userInfo = databaseUri.UserInfo.Split(':', 2);
    postgresConnectionString = new NpgsqlConnectionStringBuilder
    {
        Host = databaseUri.Host,
        Port = databaseUri.Port > 0 ? databaseUri.Port : 5432,
        Database = databaseUri.AbsolutePath.Trim('/'),
        Username = Uri.UnescapeDataString(userInfo[0]),
        Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty,
        SslMode = SslMode.Require,
    }.ConnectionString;
}
if (!string.IsNullOrWhiteSpace(postgresConnectionString))
{
    var connectionBuilder = new NpgsqlConnectionStringBuilder(postgresConnectionString)
    {
        Timeout = 30,
        CommandTimeout = 120,
        KeepAlive = 30,
        MaxPoolSize = 10,
    };
    postgresConnectionString = connectionBuilder.ConnectionString;
}
var usePostgres = !string.IsNullOrWhiteSpace(postgresConnectionString);
var dataProfile = Environment.GetEnvironmentVariable("UBND_KTYTE_DATA_PROFILE");
var configuredDataDirectory = Environment.GetEnvironmentVariable("UBND_KTYTE_DATA_DIR");
string dataDirectory;

if (string.Equals(dataProfile, "web", StringComparison.OrdinalIgnoreCase))
{
    // Web local must never inherit the desktop data directory.
    dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UBND_KTYTE",
        "web"
    );
}
else if (!string.IsNullOrWhiteSpace(configuredDataDirectory))
{
    dataDirectory = configuredDataDirectory;
}
else
{
    dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UBND_KTYTE"
    );
}

Directory.CreateDirectory(dataDirectory);
var databasePath = Path.Combine(dataDirectory, "app2026.db");
Console.WriteLine($"SQLite database path: {databasePath}");

builder.Services.AddControllers(options => options.Filters.Add<ModuleAuthorizationFilter>());

builder.Services.AddDbContext<AppDbContext>(options =>
{
    if (usePostgres)
    {
        options.UseNpgsql(postgresConnectionString, npgsqlOptions =>
            npgsqlOptions.EnableRetryOnFailure(
                maxRetryCount: 5,
                maxRetryDelay: TimeSpan.FromSeconds(10),
                errorCodesToAdd: null));
    }
    else
    {
        var connection = new SqliteConnection($"Data Source={databasePath}");
        connection.CreateFunction<string, string>(
            "unicode_lower",
            value => value?.ToLowerInvariant() ?? string.Empty
        );
        options.UseSqlite(connection, contextOwnsConnection: true);
    }
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", p =>
        p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = false,
        ValidateAudience = false,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
    };
});

builder.Services.AddAuthorization();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var sqliteImportPath = Environment.GetEnvironmentVariable("IMPORT_SQLITE_PATH");
    if (db.Database.IsNpgsql())
    {
        var schemaScript = db.Database.GenerateCreateScript()
            .Replace("CREATE TABLE \"", "CREATE TABLE IF NOT EXISTS \"")
            .Replace("CREATE UNIQUE INDEX \"", "CREATE UNIQUE INDEX IF NOT EXISTS \"")
            .Replace("CREATE INDEX \"", "CREATE INDEX IF NOT EXISTS \"");
        db.Database.ExecuteSqlRaw(schemaScript);
    }
    else
        db.Database.EnsureCreated();

    if (db.Database.IsNpgsql())
    {
        db.Database.ExecuteSqlRaw("""
            ALTER TABLE "ElderlyRecords" ADD COLUMN IF NOT EXISTS "NgaySinh" text NOT NULL DEFAULT '';
            ALTER TABLE "ElderlyRecords" ADD COLUMN IF NOT EXISTS "IsChecked" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE "TnbqSurveys" ADD COLUMN IF NOT EXISTS "IsInvalid" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "Phone" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "ObjectType" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "PhoneNumber" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "Address" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "Email" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "TaxCode" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "ExaminationDate" timestamp without time zone NOT NULL DEFAULT TIMESTAMP '0001-01-01 00:00:00';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "CitizenIdIssueDate" timestamp without time zone NULL;
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "ExaminationPlace" text NOT NULL DEFAULT '';
            ALTER TABLE "Customers" ADD COLUMN IF NOT EXISTS "BirthDate" timestamp without time zone NULL;
            ALTER TABLE "CatalogItems" ADD COLUMN IF NOT EXISTS "Location" text NOT NULL DEFAULT '';
            ALTER TABLE "OfficeMeetings" ADD COLUMN IF NOT EXISTS "MeetingType" text NOT NULL DEFAULT '';
            ALTER TABLE "OfficeMeetings" ADD COLUMN IF NOT EXISTS "MeetingTimeRange" text NULL;
            ALTER TABLE "OfficeMeetings" ADD COLUMN IF NOT EXISTS "MeetingRoom" text NULL;
            ALTER TABLE "OfficeMeetings" ADD COLUMN IF NOT EXISTS "IsPublic" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "TitleFont" text NOT NULL DEFAULT 'Times New Roman';
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "TitleText" text NOT NULL DEFAULT 'Lịch Họp - UBND xã Tân Hòa';
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "MeetingFont" text NOT NULL DEFAULT 'Times New Roman';
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "TitleFontSizePt" integer NOT NULL DEFAULT 14;
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "MeetingFontSizePt" integer NOT NULL DEFAULT 13;
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "DisplayPeriod" text NOT NULL DEFAULT 'day';
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "BackgroundImageData" bytea NULL;
            ALTER TABLE "OfficeMeetingDisplaySettings" ADD COLUMN IF NOT EXISTS "BackgroundImageContentType" text NULL;
            ALTER TABLE "OutOfAreaRecords" ADD COLUMN IF NOT EXISTS "ListType" text NOT NULL DEFAULT 'outOfArea';
            ALTER TABLE "OutOfAreaRecords" ADD COLUMN IF NOT EXISTS "NgayKham" text NOT NULL DEFAULT '';
            ALTER TABLE "OutOfAreaRecords" ADD COLUMN IF NOT EXISTS "NamSinh" text NOT NULL DEFAULT '';
            ALTER TABLE "OutOfAreaRecords" ADD COLUMN IF NOT EXISTS "ThanhTien" text NOT NULL DEFAULT '';
            ALTER TABLE "OutOfAreaRecords" ADD COLUMN IF NOT EXISTS "NgayVao" text NOT NULL DEFAULT '';
            """);
        db.Database.ExecuteSqlRaw("""
            CREATE OR REPLACE FUNCTION unicode_lower(value text)
            RETURNS text LANGUAGE sql IMMUTABLE PARALLEL SAFE
            AS 'SELECT lower(value);';
            """);

        sqliteImportPath = Environment.GetEnvironmentVariable("IMPORT_SQLITE_PATH");
        if (!string.IsNullOrWhiteSpace(sqliteImportPath))
        {
            await SqliteToPostgresImporter.ImportAsync(
                sqliteImportPath,
                db,
                scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("SqliteToPostgresImporter"));
        }
    }

    if (db.Database.IsSqlite())
    {
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS TnbqSurveys (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Year INTEGER NOT NULL, Commune TEXT NOT NULL, CommuneCode TEXT NOT NULL,
            Hamlet TEXT NOT NULL, HamletCode TEXT NOT NULL, HouseholdNumber TEXT NOT NULL,
            HeadName TEXT NOT NULL, Address TEXT NOT NULL, Phone TEXT NOT NULL,
            Members INTEGER NOT NULL, IdentityKey TEXT NOT NULL, Revision INTEGER NOT NULL, IsInvalid INTEGER NOT NULL DEFAULT 0,
            CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL, UpdatedBy TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_TnbqSurveys_Year_IdentityKey ON TnbqSurveys(Year, IdentityKey);
        CREATE TABLE IF NOT EXISTS TnbqSurveyCrops (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            HasIncome INTEGER NULL,
            RowsJson TEXT NOT NULL DEFAULT '[]',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS TnbqSurveyLivestock (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            HasIncome INTEGER NULL,
            RowsJson TEXT NOT NULL DEFAULT '[]',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS TnbqSurveyForestry (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            HasIncome INTEGER NULL,
            RowsJson TEXT NOT NULL DEFAULT '[]',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS TnbqSurveyAquaculture (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            HasIncome INTEGER NULL,
            RowsJson TEXT NOT NULL DEFAULT '[]',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS TnbqSurveyBusiness (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            HasIncome INTEGER NULL,
            RowsJson TEXT NOT NULL DEFAULT '[]',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS TnbqSurveyOtherIncome (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            DataJson TEXT NOT NULL DEFAULT '{{}}',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        CREATE TABLE IF NOT EXISTS TnbqSurveySalary (
            SurveyId INTEGER NOT NULL PRIMARY KEY,
            HasIncome INTEGER NULL,
            RowsJson TEXT NOT NULL DEFAULT '[]',
            FOREIGN KEY (SurveyId) REFERENCES TnbqSurveys(Id) ON DELETE CASCADE
        );
        """);
    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('TnbqSurveys');";
        db.Database.OpenConnection();
        var hasTnbqSurveyInvalidColumn = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "IsInvalid", StringComparison.OrdinalIgnoreCase))
                {
                    hasTnbqSurveyInvalidColumn = true;
                    break;
                }
            }
        }
        db.Database.CloseConnection();
        if (!hasTnbqSurveyInvalidColumn)
            db.Database.ExecuteSqlRaw("ALTER TABLE TnbqSurveys ADD COLUMN IsInvalid INTEGER NOT NULL DEFAULT 0;");
    }

    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS UserModuleAccesses (
            UserId INTEGER NOT NULL PRIMARY KEY,
            ModuleIds TEXT NOT NULL DEFAULT '[]',
            IsActive INTEGER NOT NULL DEFAULT 1,
            FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
        );
        """);
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS OfficeMeetings (
            Id INTEGER NOT NULL CONSTRAINT PK_OfficeMeetings PRIMARY KEY AUTOINCREMENT,
            Number TEXT NOT NULL,
            MeetingDate TEXT NOT NULL,
            MeetingType TEXT NOT NULL DEFAULT 'Họp Trực Tuyến',
            MeetingTimeRange TEXT NULL,
            MeetingRoom TEXT NULL,
            IsPublic INTEGER NOT NULL DEFAULT 0,
            Content TEXT NOT NULL,
            AttendeeCount INTEGER NOT NULL,
            AttachmentName TEXT NULL,
            AttachmentPath TEXT NULL,
            CreatedAt TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_OfficeMeetings_MeetingDate ON OfficeMeetings (MeetingDate);
        """);
    try { db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetings ADD COLUMN MeetingType TEXT NOT NULL DEFAULT 'Họp Trực Tuyến';"); } catch { }
    try { db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetings ADD COLUMN MeetingTimeRange TEXT NULL;"); } catch { }
    try { db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetings ADD COLUMN MeetingRoom TEXT NULL;"); } catch { }
    try { db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetings ADD COLUMN IsPublic INTEGER NOT NULL DEFAULT 0;"); } catch { }
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS TnbqHouseholds (
            Id INTEGER NOT NULL CONSTRAINT PK_TnbqHouseholds PRIMARY KEY AUTOINCREMENT,
            Year INTEGER NOT NULL, HouseNumber TEXT NOT NULL, HouseholdNumber TEXT NOT NULL,
            HeadName TEXT NOT NULL, Address TEXT NOT NULL, Members INTEGER NOT NULL,
            Note TEXT NOT NULL, Province TEXT NOT NULL, Commune TEXT NOT NULL,
            Hamlet TEXT NOT NULL, AreaType TEXT NOT NULL, Preparer TEXT NOT NULL,
            Phone TEXT NOT NULL, CreatedAt TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_TnbqHouseholds_Year ON TnbqHouseholds(Year);
        CREATE INDEX IF NOT EXISTS IX_TnbqHouseholds_Year_Hamlet ON TnbqHouseholds(Year, Hamlet);
        """);
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS TnbqCommunes (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Name TEXT NOT NULL, Code TEXT NOT NULL, Province TEXT NOT NULL,
            IsDefault INTEGER NOT NULL DEFAULT 0
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_TnbqCommunes_Code ON TnbqCommunes(Code);
        CREATE TABLE IF NOT EXISTS TnbqHamlets (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            CommuneId INTEGER NOT NULL, Name TEXT NOT NULL, Code TEXT NOT NULL,
            IsDefault INTEGER NOT NULL DEFAULT 0,
            FOREIGN KEY (CommuneId) REFERENCES TnbqCommunes(Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_TnbqHamlets_CommuneId_Code ON TnbqHamlets(CommuneId, Code);
        """);

    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS TanHoaAdmissionTcRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Stt TEXT NULL, HoTen TEXT NULL, SoTheBhyt TEXT NULL, NamSinh TEXT NULL,
            GioiTinh TEXT NULL, NgheNghiep TEXT NULL, DiaChi TEXT NULL, ChanDoanVaoVien TEXT NULL,
            SourceFileName TEXT NULL, ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS TanHoaPaidKskRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Stt TEXT NULL, HoTen TEXT NULL, NamSinh TEXT NULL,
            GioiTinh TEXT NULL, Cccd TEXT NULL, DiaChi TEXT NULL,
            SourceFileName TEXT NULL, ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ElderlyRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            HoTen TEXT NOT NULL, NamSinh TEXT NOT NULL, GioiTinh TEXT NOT NULL,
            Cccd TEXT NOT NULL, DiaChi TEXT NOT NULL, NgayKham TEXT NOT NULL,
            ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS UpdatedInformationRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Stt TEXT NOT NULL, Cccd TEXT NOT NULL, HoTen TEXT NOT NULL, DiaChi TEXT NOT NULL,
            ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS TanHoaNkRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Cccd TEXT NULL, NgaySinh TEXT NULL, NamSinh TEXT NULL,
            HoTen TEXT NULL, DiaChi TEXT NULL, SoTheBhyt TEXT NULL,
            SourceFileName TEXT NULL, ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS TanHoaRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Cccd TEXT NULL, NgaySinh TEXT NULL, NamSinh TEXT NULL,
            HoTen TEXT NULL, DiaChi TEXT NULL, SoTheBhyt TEXT NULL,
            SourceFileName TEXT NULL, ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS TtytKvTcRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            Stt TEXT NOT NULL, HoTen TEXT NOT NULL, NamSinh TEXT NOT NULL,
            GioiTinh TEXT NOT NULL, Cccd TEXT NOT NULL, DiaChi TEXT NOT NULL,
            NgayVao TEXT NOT NULL, SourceFileName TEXT NOT NULL, ImportedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS OutOfAreaRecords (
            Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            ListType TEXT NOT NULL DEFAULT 'outOfArea', Stt TEXT NOT NULL, NgayKham TEXT NOT NULL,
            HoTen TEXT NOT NULL, GioiTinh TEXT NOT NULL, NgaySinh TEXT NOT NULL, NamSinh TEXT NOT NULL,
            Cccd TEXT NOT NULL, DiaChi TEXT NOT NULL, ThanhTien TEXT NOT NULL, GhiChu TEXT NOT NULL,
            NgayVao TEXT NOT NULL, DiaChiKhamSucKhoe TEXT NOT NULL,
            SourceFileName TEXT NOT NULL, ImportedAt TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS IX_OutOfAreaRecords_Cccd ON OutOfAreaRecords (Cccd);
        CREATE TABLE IF NOT EXISTS ExaminationNumbers (
            CustomerId INTEGER NOT NULL PRIMARY KEY,
            ExaminationDate TEXT NOT NULL,
            Number INTEGER NOT NULL,
            FOREIGN KEY (CustomerId) REFERENCES Customers (Id) ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS IX_ExaminationNumbers_ExaminationDate_Number
            ON ExaminationNumbers (ExaminationDate, Number);
        """);
    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('OutOfAreaRecords');";
        db.Database.OpenConnection();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = command.ExecuteReader())
            while (reader.Read()) columns.Add(reader.GetString(1));
        db.Database.CloseConnection();
        if (!columns.Contains("ListType"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OutOfAreaRecords ADD COLUMN ListType TEXT NOT NULL DEFAULT 'outOfArea';");
        if (!columns.Contains("NgayKham"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OutOfAreaRecords ADD COLUMN NgayKham TEXT NOT NULL DEFAULT '';");
        if (!columns.Contains("NamSinh"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OutOfAreaRecords ADD COLUMN NamSinh TEXT NOT NULL DEFAULT '';");
        if (!columns.Contains("ThanhTien"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OutOfAreaRecords ADD COLUMN ThanhTien TEXT NOT NULL DEFAULT '';");
        if (!columns.Contains("NgayVao"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OutOfAreaRecords ADD COLUMN NgayVao TEXT NOT NULL DEFAULT '';");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_OutOfAreaRecords_ListType ON OutOfAreaRecords (ListType);");
    }
    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('ElderlyRecords');";
        db.Database.OpenConnection();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = command.ExecuteReader())
            while (reader.Read()) columns.Add(reader.GetString(1));
        db.Database.CloseConnection();
        if (!columns.Contains("NgaySinh"))
            db.Database.ExecuteSqlRaw("ALTER TABLE ElderlyRecords ADD COLUMN NgaySinh TEXT NOT NULL DEFAULT '';");
        if (!columns.Contains("IsChecked"))
            db.Database.ExecuteSqlRaw("ALTER TABLE ElderlyRecords ADD COLUMN IsChecked INTEGER NOT NULL DEFAULT 0;");
    }
    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('Customers');";
        db.Database.OpenConnection();
        var hasBirthDateColumn = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "BirthDate", StringComparison.OrdinalIgnoreCase))
                {
                    hasBirthDateColumn = true;
                    break;
                }
            }
        }
        db.Database.CloseConnection();

        if (!hasBirthDateColumn)
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE Customers ADD COLUMN BirthDate TEXT NULL;");
        }
    }

    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('Customers');";
        db.Database.OpenConnection();
        var hasPhoneNumberColumn = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "PhoneNumber", StringComparison.OrdinalIgnoreCase))
                {
                    hasPhoneNumberColumn = true;
                    break;
                }
            }
        }
        db.Database.CloseConnection();

        if (!hasPhoneNumberColumn)
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE Customers ADD COLUMN PhoneNumber TEXT NOT NULL DEFAULT '';");
        }
    }

    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('Customers');";
        db.Database.OpenConnection();
        var hasObjectTypeColumn = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "ObjectType", StringComparison.OrdinalIgnoreCase))
                {
                    hasObjectTypeColumn = true;
                    break;
                }
            }
        }
        db.Database.CloseConnection();

        if (!hasObjectTypeColumn)
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE Customers ADD COLUMN ObjectType TEXT NOT NULL DEFAULT '';");
        }
    }

    db.Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS CatalogItems (
        Id INTEGER NOT NULL CONSTRAINT PK_CatalogItems PRIMARY KEY AUTOINCREMENT,
        Category TEXT NOT NULL,
        Name TEXT NOT NULL,
        IsDefault INTEGER NOT NULL DEFAULT 0
    );");

    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('CatalogItems');";
        db.Database.OpenConnection();
        var hasDefaultColumn = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "IsDefault", StringComparison.OrdinalIgnoreCase))
                {
                    hasDefaultColumn = true;
                    break;
                }
            }
        }
        db.Database.CloseConnection();

        if (!hasDefaultColumn)
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE CatalogItems ADD COLUMN IsDefault INTEGER NOT NULL DEFAULT 0;");
        }
    }
    db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_CatalogItems_Category_Name ON CatalogItems (Category, Name);");
    try { db.Database.ExecuteSqlRaw("ALTER TABLE CatalogItems ADD COLUMN Location TEXT NOT NULL DEFAULT '';"); } catch { }
    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('Customers');";
        db.Database.OpenConnection();
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read()) columns.Add(reader.GetString(1));
        }
        db.Database.CloseConnection();
        if (!columns.Contains("CitizenIdIssueDate"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Customers ADD COLUMN CitizenIdIssueDate TEXT NULL;");
        if (!columns.Contains("ExaminationPlace"))
            db.Database.ExecuteSqlRaw("ALTER TABLE Customers ADD COLUMN ExaminationPlace TEXT NOT NULL DEFAULT '';");
    }
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_Customers_Code ON Customers (Code);");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_Customers_ExaminationDate ON Customers (ExaminationDate);");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_Customers_Name ON Customers (Name);");
    db.Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS MedicalRecords (
        Id INTEGER NOT NULL CONSTRAINT PK_MedicalRecords PRIMARY KEY AUTOINCREMENT,
        SequenceNumber INTEGER NULL,
        PatientId TEXT NOT NULL,
        FullName TEXT NOT NULL,
        DateOfBirth TEXT NULL,
        Gender TEXT NOT NULL,
        PhoneNumber TEXT NOT NULL,
        CitizenId TEXT NOT NULL,
        HealthInsuranceNumber TEXT NOT NULL,
        Address TEXT NOT NULL,
        Note TEXT NOT NULL,
        SourceFileName TEXT NOT NULL,
        ImportedAt TEXT NOT NULL
    );");
    // PID của dữ liệu y bạ được phép trùng theo yêu cầu import nguyên trạng.
    db.Database.ExecuteSqlRaw("DROP INDEX IF EXISTS IX_MedicalRecords_PatientId;");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_MedicalRecords_PatientId ON MedicalRecords (PatientId);");
    db.Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS TanChauInpatientRecords (
        Id INTEGER NOT NULL CONSTRAINT PK_TanChauInpatientRecords PRIMARY KEY AUTOINCREMENT,
        Stt TEXT NOT NULL, HoTen TEXT NOT NULL, SoCccd TEXT NOT NULL, NgaySinh TEXT NOT NULL,
        GioiTinh TEXT NOT NULL, MaQuocTich TEXT NOT NULL, MaDanToc TEXT NOT NULL, DiaChi TEXT NOT NULL,
        MaHuyenCuTru TEXT NOT NULL, MaXaCuTru TEXT NOT NULL, DienThoai TEXT NOT NULL, MaTheBhyt TEXT NOT NULL,
        MaDkbd TEXT NOT NULL, GtTheTu TEXT NOT NULL, GtTheDen TEXT NOT NULL, NgayMienCct TEXT NOT NULL,
        LyDoVv TEXT NOT NULL, LyDoVnt TEXT NOT NULL, MaLyDoVnt TEXT NOT NULL, ChanDoanVao TEXT NOT NULL,
        ChanDoanRv TEXT NOT NULL, MaBenhChinh TEXT NOT NULL, MaBenhKt TEXT NOT NULL, MaBenhYhct TEXT NOT NULL,
        MaPtttQt TEXT NOT NULL, MaNoiDi TEXT NOT NULL, MaNoiDen TEXT NOT NULL, SoNgayDtri TEXT NOT NULL,
        SourceFileName TEXT NOT NULL, ImportedAt TEXT NOT NULL
    );");
    db.Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS TanChauOutpatientRecords (
        Id INTEGER NOT NULL CONSTRAINT PK_TanChauOutpatientRecords PRIMARY KEY AUTOINCREMENT,
        HoTen TEXT NOT NULL, NamSinh TEXT NOT NULL, GioiTinh TEXT NOT NULL,
        Cccd TEXT NOT NULL, DiaChi TEXT NOT NULL,
        SourceFileName TEXT NOT NULL, ImportedAt TEXT NOT NULL
    );");
    db.Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS CampaignHamletStats (
        Id INTEGER NOT NULL CONSTRAINT PK_CampaignHamletStats PRIMARY KEY AUTOINCREMENT,
        HamletId INTEGER NOT NULL,
        TargetCount INTEGER NOT NULL DEFAULT 0,
        InformationIssuedCount INTEGER NOT NULL DEFAULT 0
    );");
    db.Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS CommuneSubjectRecords (
        Id INTEGER NOT NULL CONSTRAINT PK_CommuneSubjectRecords PRIMARY KEY AUTOINCREMENT,
        Stt TEXT NOT NULL, HoTen TEXT NOT NULL, NgaySinh TEXT NOT NULL, Cccd TEXT NOT NULL, DiaChi TEXT NOT NULL,
        DoiTuong TEXT NOT NULL, SourceFileName TEXT NOT NULL, ImportedAt TEXT NOT NULL
    );");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_CommuneSubjectRecords_DoiTuong ON CommuneSubjectRecords (DoiTuong);");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_CommuneSubjectRecords_Cccd ON CommuneSubjectRecords (Cccd);");
    db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS IX_CommuneSubjectRecords_HoTen ON CommuneSubjectRecords (HoTen);");
    using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info('CommuneSubjectRecords');";
        db.Database.OpenConnection();
        var hasNgaySinhColumn = false;
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), "NgaySinh", StringComparison.OrdinalIgnoreCase))
                {
                    hasNgaySinhColumn = true;
                    break;
                }
            }
        }
        db.Database.CloseConnection();
        if (!hasNgaySinhColumn)
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE CommuneSubjectRecords ADD COLUMN NgaySinh TEXT NOT NULL DEFAULT '';");
        }
    }
    db.Database.ExecuteSqlRaw("CREATE UNIQUE INDEX IF NOT EXISTS IX_CampaignHamletStats_HamletId ON CampaignHamletStats (HamletId);");
    }

    if (db.Database.IsSqlite())
    {
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS OfficeMeetingDisplaySettings (
                Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1),
                RefreshSeconds INTEGER NOT NULL DEFAULT 15,
                ScrollSeconds INTEGER NOT NULL DEFAULT 45,
                TitleText TEXT NOT NULL DEFAULT 'Lịch Họp - UBND xã Tân Hòa',
                TitleFont TEXT NOT NULL DEFAULT 'Times New Roman',
                MeetingFont TEXT NOT NULL DEFAULT 'Times New Roman',
                TitleFontSizePt INTEGER NOT NULL DEFAULT 14,
                MeetingFontSizePt INTEGER NOT NULL DEFAULT 13,
                DisplayPeriod TEXT NOT NULL DEFAULT 'day',
                BackgroundImageData BLOB NULL,
                BackgroundImageContentType TEXT NULL
            );
            """);
        using var settingsCommand = db.Database.GetDbConnection().CreateCommand();
        settingsCommand.CommandText = "PRAGMA table_info('OfficeMeetingDisplaySettings');";
        db.Database.OpenConnection();
        var settingsColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = settingsCommand.ExecuteReader())
            while (reader.Read()) settingsColumns.Add(reader.GetString(1));
        db.Database.CloseConnection();
        if (!settingsColumns.Contains("TitleFont"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN TitleFont TEXT NOT NULL DEFAULT 'Times New Roman';");
        if (!settingsColumns.Contains("TitleText"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN TitleText TEXT NOT NULL DEFAULT 'Lịch Họp - UBND xã Tân Hòa';");
        if (!settingsColumns.Contains("MeetingFont"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN MeetingFont TEXT NOT NULL DEFAULT 'Times New Roman';");
        if (!settingsColumns.Contains("TitleFontSizePt"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN TitleFontSizePt INTEGER NOT NULL DEFAULT 14;");
        if (!settingsColumns.Contains("MeetingFontSizePt"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN MeetingFontSizePt INTEGER NOT NULL DEFAULT 13;");
        if (!settingsColumns.Contains("DisplayPeriod"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN DisplayPeriod TEXT NOT NULL DEFAULT 'day';");
        if (!settingsColumns.Contains("BackgroundImageData"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN BackgroundImageData BLOB NULL;");
        if (!settingsColumns.Contains("BackgroundImageContentType"))
            db.Database.ExecuteSqlRaw("ALTER TABLE OfficeMeetingDisplaySettings ADD COLUMN BackgroundImageContentType TEXT NULL;");
    }
    if (!db.OfficeMeetingDisplaySettings.Any())
    {
        db.OfficeMeetingDisplaySettings.Add(new backend.Models.OfficeMeetingDisplaySettings());
        db.SaveChanges();
    }

    db.CatalogItems.Where(x => x.Category == "address").ExecuteDelete();

    var catalogDefaults = new Dictionary<string, string[]>
    {
        ["objectType"] = new[] { "CÔNG CHỨC", "DÂN QUÂN", "GIÁO VIÊN", "NGƯỜI CAO TUỔI", "DƯỚI 18", "NGƯỜI DÂN", "THƯƠNG BINH", "KHUYẾT TẬT" },
        ["occupation"] = new[] { "NÔNG DÂN", "CÔNG NHÂN", "BUÔN BÁN", "KINH DOANH", "CÁN BỘ, CÔNG CHỨC", "VIÊN CHỨC", "GIÁO VIÊN", "LAO ĐỘNG TỰ DO", "NỘI TRỢ", "HỌC SINH, SINH VIÊN" },
        ["examinationPlace"] = new[] { "TRẠM Y TẾ XÃ", "TRUNG TÂM Y TẾ HUYỆN", "BỆNH VIỆN ĐA KHOA", "TỰ NGUYỆN", "NƠI KHÁC" }
    };

    foreach (var (category, names) in catalogDefaults)
    {
        if (!db.CatalogItems.Any(x => x.Category == category))
        {
            db.CatalogItems.AddRange(names.Select(name => new backend.Models.CatalogItem { Category = category, Name = name }));
        }
    }
    db.SaveChanges();

    if (!db.Users.Any())
    {
        db.Users.Add(new backend.Models.User
        {
            Username = "admin",
            Password = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Quản trị viên",
            Role = "Admin"
        });
        db.SaveChanges();
    }
}

// Seed once: preserve changed credentials on subsequent application starts.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.ExecuteSqlRaw("""
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_Users_NormalizedUsername" ON "Users" (lower("Username"));
        """);
    if (!db.Users.Any(x => x.Username.ToLower() == "quantrihethong"))
    {
        db.Users.Add(new backend.Models.User
        {
            Username = "quantrihethong",
            Password = BCrypt.Net.BCrypt.HashPassword("123456"),
            FullName = "Quản trị hệ thống",
            Role = ModuleAccess.SystemAdminRole
        });
        db.SaveChanges();
    }
}

app.UseSwagger();
app.UseSwaggerUI();

app.UseCors("AllowAll");

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
