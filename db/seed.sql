/*
  Sample database "HarborBikes": an invented city bike rental.
  Run with sqlcmd and the variable ReaderPassword. The script can be run again; it changes nothing that exists.

  Schemas:
    rental  stations, bikes, rentals          readable by the MCP login
    crm     customers (with personal data)    readable by the MCP login, Email and Phone are masked
    hr      staff and salaries                not granted to the MCP login
*/
IF DB_ID(N'HarborBikes') IS NULL
    CREATE DATABASE HarborBikes;
GO

USE HarborBikes;
GO

IF SCHEMA_ID(N'rental') IS NULL EXEC (N'CREATE SCHEMA rental');
IF SCHEMA_ID(N'crm') IS NULL EXEC (N'CREATE SCHEMA crm');
IF SCHEMA_ID(N'hr') IS NULL EXEC (N'CREATE SCHEMA hr');
GO

IF OBJECT_ID(N'rental.Stations', N'U') IS NULL
BEGIN
    CREATE TABLE rental.Stations
    (
        StationId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Stations PRIMARY KEY,
        Name nvarchar(100) NOT NULL CONSTRAINT UQ_Stations_Name UNIQUE,
        District nvarchar(50) NOT NULL,
        Capacity int NOT NULL,
        OpenedOn date NOT NULL
    );

    INSERT INTO rental.Stations (Name, District, Capacity, OpenedOn)
    VALUES (N'Lighthouse Pier', N'Harbor', 24, '2021-04-01'),
           (N'Fish Market', N'Harbor', 18, '2021-04-01'),
           (N'Old Customs House', N'Harbor', 20, '2021-06-15'),
           (N'Tannery Bridge', N'Riverside', 16, '2021-09-01'),
           (N'Mill Park', N'Riverside', 30, '2022-03-10'),
           (N'Boathouse Row', N'Riverside', 12, '2022-03-10'),
           (N'Central Library', N'Center', 28, '2022-05-20'),
           (N'Clock Square', N'Center', 32, '2022-05-20'),
           (N'Theatre Lane', N'Center', 14, '2023-02-01'),
           (N'Hilltop Gardens', N'Uptown', 16, '2023-07-12'),
           (N'Observatory', N'Uptown', 10, '2024-04-05'),
           (N'North Depot', N'Uptown', 40, '2024-04-05');
END;
GO

IF OBJECT_ID(N'rental.Bikes', N'U') IS NULL
BEGIN
    CREATE TABLE rental.Bikes
    (
        BikeId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Bikes PRIMARY KEY,
        Model nvarchar(50) NOT NULL,
        IsElectric bit NOT NULL,
        HomeStationId int NOT NULL CONSTRAINT FK_Bikes_Stations REFERENCES rental.Stations (StationId),
        InServiceSince date NOT NULL,
        Retired bit NOT NULL CONSTRAINT DF_Bikes_Retired DEFAULT (0)
    );

    CREATE INDEX IX_Bikes_HomeStationId ON rental.Bikes (HomeStationId);

    WITH digits AS (SELECT v FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) AS d (v)),
         numbers AS (SELECT a.v + b.v * 10 + c.v * 100 + 1 AS n FROM digits a CROSS JOIN digits b CROSS JOIN digits c)
    INSERT INTO rental.Bikes (Model, IsElectric, HomeStationId, InServiceSince, Retired)
    SELECT CHOOSE(n % 4 + 1, N'Gull City', N'Gull Cargo', N'Tern E-Assist', N'Heron Tour'),
           CASE WHEN n % 4 = 2 THEN 1 ELSE 0 END,
           n % 12 + 1,
           DATEADD(DAY, n * 9, '2021-04-01'),
           CASE WHEN n % 29 = 0 THEN 1 ELSE 0 END
    FROM numbers
    WHERE n <= 120
    ORDER BY n;
END;
GO

IF OBJECT_ID(N'crm.Customers', N'U') IS NULL
BEGIN
    CREATE TABLE crm.Customers
    (
        CustomerId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
        FullName nvarchar(100) NOT NULL,
        Email nvarchar(200) MASKED WITH (FUNCTION = 'email()') NOT NULL,
        Phone varchar(30) MASKED WITH (FUNCTION = 'default()') NULL,
        City nvarchar(50) NOT NULL,
        Membership nvarchar(20) NOT NULL,
        JoinedOn date NOT NULL
    );

    CREATE INDEX IX_Customers_City ON crm.Customers (City) INCLUDE (Membership);

    WITH digits AS (SELECT v FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) AS d (v)),
         numbers AS (SELECT a.v + b.v * 10 + c.v * 100 + 1 AS n FROM digits a CROSS JOIN digits b CROSS JOIN digits c),
         people AS
         (
             SELECT n,
                    CHOOSE(n % 10 + 1, N'Ada', N'Bruno', N'Clara', N'Dmitri', N'Elif', N'Farid', N'Greta', N'Hugo', N'Ines', N'Jonas') AS FirstName,
                    CHOOSE(n % 13 + 1, N'Lindqvist', N'Marek', N'Okafor', N'Petrov', N'Quint', N'Rossi', N'Sato', N'Tamm', N'Ueda', N'Varga', N'Weber', N'Yilmaz', N'Zeller') AS LastName
             FROM numbers
             WHERE n <= 300
         )
    INSERT INTO crm.Customers (FullName, Email, Phone, City, Membership, JoinedOn)
    SELECT FirstName + N' ' + LastName,
           LOWER(FirstName + N'.' + LastName) + CAST(n AS nvarchar(10)) + N'@example.com',
           CASE WHEN n % 7 = 0 THEN NULL ELSE '+1-555-01' + RIGHT('00' + CAST(n % 100 AS varchar(2)), 2) END,
           CHOOSE(n % 4 + 1, N'Port Arden', N'Millbrook', N'Kestrel Bay', N'Upper Wick'),
           CHOOSE(n % 3 + 1, N'pay-as-you-go', N'monthly', N'yearly'),
           DATEADD(DAY, n * 3, '2022-01-10')
    FROM people
    ORDER BY n;
END;
GO

IF OBJECT_ID(N'hr.Staff', N'U') IS NULL
BEGIN
    CREATE TABLE hr.Staff
    (
        StaffId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Staff PRIMARY KEY,
        FullName nvarchar(100) NOT NULL,
        Role nvarchar(50) NOT NULL,
        MonthlySalary decimal(10, 2) NOT NULL
    );

    INSERT INTO hr.Staff (FullName, Role, MonthlySalary)
    VALUES (N'Mara Olsen', N'Operations lead', 5200.00),
           (N'Teo Brandt', N'Mechanic', 3400.00),
           (N'Sana Iqbal', N'Mechanic', 3450.00),
           (N'Luca Ferri', N'Support agent', 2900.00),
           (N'Noor Haddad', N'Support agent', 2950.00),
           (N'Piet Jansen', N'Dispatcher', 3100.00);
END;
GO

IF OBJECT_ID(N'rental.Rentals', N'U') IS NULL
BEGIN
    CREATE TABLE rental.Rentals
    (
        RentalId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Rentals PRIMARY KEY,
        CustomerId int NOT NULL CONSTRAINT FK_Rentals_Customers REFERENCES crm.Customers (CustomerId),
        BikeId int NOT NULL CONSTRAINT FK_Rentals_Bikes REFERENCES rental.Bikes (BikeId),
        StartStationId int NOT NULL CONSTRAINT FK_Rentals_StartStation REFERENCES rental.Stations (StationId),
        EndStationId int NULL CONSTRAINT FK_Rentals_EndStation REFERENCES rental.Stations (StationId),
        HandledByStaffId int NULL CONSTRAINT FK_Rentals_Staff REFERENCES hr.Staff (StaffId),
        StartedAt datetime2(0) NOT NULL,
        DurationMinutes int NULL,
        Cost decimal(8, 2) NULL
    );

    CREATE INDEX IX_Rentals_CustomerId ON rental.Rentals (CustomerId);
    CREATE INDEX IX_Rentals_StartedAt ON rental.Rentals (StartedAt) INCLUDE (StartStationId, Cost);

    WITH digits AS (SELECT v FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) AS d (v)),
         numbers AS (SELECT a.v + b.v * 10 + c.v * 100 + d.v * 1000 + 1 AS n FROM digits a CROSS JOIN digits b CROSS JOIN digits c CROSS JOIN digits d)
    INSERT INTO rental.Rentals (CustomerId, BikeId, StartStationId, EndStationId, HandledByStaffId, StartedAt, DurationMinutes, Cost)
    SELECT n * 7 % 300 + 1,
           n * 13 % 120 + 1,
           n * 5 % 12 + 1,
           CASE WHEN n > 4990 THEN NULL ELSE n * 11 % 12 + 1 END,
           CASE WHEN n % 50 = 0 THEN n % 6 + 1 ELSE NULL END,
           DATEADD(MINUTE, n * 97, '2025-01-01T06:00:00'),
           CASE WHEN n > 4990 THEN NULL ELSE 5 + n * 11 % 115 END,
           CASE WHEN n > 4990 THEN NULL ELSE CAST(1.00 + (5 + n * 11 % 115) * 0.15 AS decimal(8, 2)) END
    FROM numbers
    WHERE n <= 5000
    ORDER BY n;
END;
GO

CREATE OR ALTER VIEW rental.StationUsage
AS
SELECT s.StationId,
       s.Name,
       s.District,
       COUNT(r.RentalId) AS RentalsStarted,
       AVG(CAST(r.DurationMinutes AS decimal(10, 2))) AS AverageMinutes,
       SUM(r.Cost) AS Revenue
FROM rental.Stations s
LEFT JOIN rental.Rentals r ON r.StartStationId = s.StationId
GROUP BY s.StationId, s.Name, s.District;
GO

/*
  The MCP login. It can only read the two schemas and ask for query plans.
  It is in no database role, so it cannot write, create objects or see the hr schema.
*/
IF SUSER_ID(N'mcp_reader') IS NULL
    CREATE LOGIN mcp_reader WITH PASSWORD = N'$(ReaderPassword)', DEFAULT_DATABASE = HarborBikes;
ELSE
    ALTER LOGIN mcp_reader WITH PASSWORD = N'$(ReaderPassword)';
GO

IF DATABASE_PRINCIPAL_ID(N'mcp_reader') IS NULL
    CREATE USER mcp_reader FOR LOGIN mcp_reader WITH DEFAULT_SCHEMA = rental;
GO

GRANT SELECT ON SCHEMA::rental TO mcp_reader;
GRANT SELECT ON SCHEMA::crm TO mcp_reader;
GRANT SHOWPLAN TO mcp_reader;
GO
