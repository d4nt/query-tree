-- Sample "sales" schema for SQL Server: the same tables and rows as
-- docker/seed/postgres/01-sample-sales.sql, so reports give the same answers on every
-- database. SQL Server's image has no init-script hook, so docker/live-db-tests.sh runs
-- this with sqlcmd after the server starts (or run it yourself, see docs/dev.md):
--
--   docker compose exec mssql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa \
--     -P 'QueryTree!dev' -b -i /seed/01-sample-sales.sql
--
-- Safe to run again: it creates the `querytree` database and the tables only when missing.
-- Deterministic data: no RAND()/NEWID() so row counts and totals are stable.

IF DB_ID('querytree') IS NULL CREATE DATABASE querytree;
GO
USE querytree;
GO
IF OBJECT_ID('dbo.customers') IS NOT NULL
BEGIN
    PRINT 'Sample sales schema already present; nothing to do.';
    SET NOEXEC ON;
END
GO

CREATE TABLE customers (
    customer_id   INT IDENTITY(1, 1) PRIMARY KEY,
    name          NVARCHAR(100) NOT NULL,
    city          NVARCHAR(100) NOT NULL,
    country       NVARCHAR(100) NOT NULL,
    signed_up_on  DATE NOT NULL
);

CREATE TABLE products (
    product_id    INT IDENTITY(1, 1) PRIMARY KEY,
    name          NVARCHAR(100) NOT NULL,
    category      NVARCHAR(100) NOT NULL,
    unit_price    DECIMAL(10, 2) NOT NULL
);

CREATE TABLE orders (
    order_id      INT IDENTITY(1, 1) PRIMARY KEY,
    customer_id   INT NOT NULL CONSTRAINT fk_orders_customer REFERENCES customers (customer_id),
    order_date    DATE NOT NULL,
    status        NVARCHAR(20) NOT NULL,
    total_amount  DECIMAL(12, 2) NOT NULL
);

CREATE TABLE order_items (
    order_item_id INT IDENTITY(1, 1) PRIMARY KEY,
    order_id      INT NOT NULL CONSTRAINT fk_order_items_order REFERENCES orders (order_id),
    product_id    INT NOT NULL CONSTRAINT fk_order_items_product REFERENCES products (product_id),
    quantity      INT NOT NULL
);

INSERT INTO customers (name, city, country, signed_up_on) VALUES
    (N'Contoso B.V.',          N'Amsterdam',     N'Netherlands', '2023-02-11'),
    (N'Fabrikam Inc.',         N'Seattle',       N'USA',         '2023-03-05'),
    (N'Northwind Retail',      N'Hamburg',       N'Germany',     '2023-04-19'),
    (N'Litware, Inc.',         N'Denver',        N'USA',         '2023-06-01'),
    (N'Wide World Importers',  N'London',        N'UK',          '2023-07-23'),
    (N'Tailspin Traders',      N'Auckland',      N'New Zealand', '2023-09-14'),
    (N'Proseware, Inc.',       N'San Francisco', N'USA',         '2024-01-08'),
    (N'Alpine Ski Haus',       N'Innsbruck',     N'Austria',     '2024-02-27'),
    (N'Coho Winery',           N'Napa',          N'USA',         '2024-05-03'),
    (N'Margie''s Travel',      N'Sydney',        N'Australia',   '2024-08-16'),
    (N'Adventure Works',       N'Bothell',       N'USA',         '2024-10-02'),
    (N'Blue Yonder Airlines',  N'Paris',         N'France',      '2025-01-20');

INSERT INTO products (name, category, unit_price) VALUES
    (N'Trail Shoes',   N'Footwear',    89.00),
    (N'Rain Jacket',   N'Outerwear',  149.50),
    (N'Wool Socks',    N'Accessories', 12.00),
    (N'Day Pack',      N'Bags',        65.00),
    (N'Head Torch',    N'Accessories', 34.99),
    (N'Down Vest',     N'Outerwear',  119.00),
    (N'Water Bottle',  N'Accessories', 18.50),
    (N'Hiking Poles',  N'Equipment',   79.00);

-- 240 orders spread over 2025, cycling through customers and statuses
-- (a recursive CTE rather than GENERATE_SERIES, which needs compatibility level 160).
WITH seq (g) AS (SELECT 1 UNION ALL SELECT g + 1 FROM seq WHERE g < 240)
INSERT INTO orders (customer_id, order_date, status, total_amount)
SELECT
    ((g - 1) % 12) + 1,
    DATEADD(DAY, (g * 37) % 334, CAST('2025-01-01' AS DATE)),
    CASE WHEN g % 11 = 0 THEN N'Cancelled' WHEN g % 5 = 0 THEN N'Pending' ELSE N'Shipped' END,
    ROUND(CAST(40 + (g * 53) % 460 AS DECIMAL(12, 2)) + ((g % 7) * 0.25), 2)
FROM seq
ORDER BY g
OPTION (MAXRECURSION 300);

WITH seq (o) AS (SELECT 1 UNION ALL SELECT o + 1 FROM seq WHERE o < 240)
INSERT INTO order_items (order_id, product_id, quantity)
SELECT o, ((o + k) % 8) + 1, ((o + k) % 4) + 1
FROM seq CROSS JOIN (VALUES (0), (1)) AS ks (k)
ORDER BY o, k
OPTION (MAXRECURSION 300);
GO

SET NOEXEC OFF;
GO
