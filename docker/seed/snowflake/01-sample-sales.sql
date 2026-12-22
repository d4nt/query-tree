-- Sample "sales" schema for Snowflake: the same tables and rows as
-- docker/seed/postgres/01-sample-sales.sql, so reports give the same answers on every
-- database. There is no Snowflake container: run this once on a (trial) account, with a role
-- that may create databases, in a Snowsight SQL file (Run all) or with the Snowflake CLI:
--
--   snow sql -f docker/seed/snowflake/01-sample-sales.sql
--
-- It creates the database QUERYTREE with the sample tables in PUBLIC, and a second schema,
-- SALES_EXTRA, with two views only the live Snowflake tests use (docs/dev.md): timestamps with
-- and without a time zone, and dates relative to today.
--
-- Safe to run again: tables are only created when missing and only filled when empty.
-- Deterministic data: no RANDOM() so row counts and totals are stable. Names are unquoted, so
-- Snowflake stores them in UPPER case (CUSTOMERS.CUSTOMER_ID). Ids are written out rather than
-- AUTOINCREMENT, which doesn't promise gap-free, ordered values. Keys are declared but
-- informational: Snowflake doesn't enforce them, QueryTree reads them to suggest joins.

CREATE DATABASE IF NOT EXISTS QUERYTREE;
CREATE SCHEMA IF NOT EXISTS QUERYTREE.PUBLIC;
CREATE SCHEMA IF NOT EXISTS QUERYTREE.SALES_EXTRA;
USE SCHEMA QUERYTREE.PUBLIC;

CREATE TABLE IF NOT EXISTS customers (
    customer_id   INTEGER NOT NULL PRIMARY KEY,
    name          VARCHAR NOT NULL,
    city          VARCHAR NOT NULL,
    country       VARCHAR NOT NULL,
    signed_up_on  DATE NOT NULL
);

CREATE TABLE IF NOT EXISTS products (
    product_id    INTEGER NOT NULL PRIMARY KEY,
    name          VARCHAR NOT NULL,
    category      VARCHAR NOT NULL,
    unit_price    NUMBER(10, 2) NOT NULL
);

CREATE TABLE IF NOT EXISTS orders (
    order_id      INTEGER NOT NULL PRIMARY KEY,
    customer_id   INTEGER NOT NULL REFERENCES customers (customer_id),
    order_date    DATE NOT NULL,
    status        VARCHAR NOT NULL,
    total_amount  NUMBER(12, 2) NOT NULL
);

CREATE TABLE IF NOT EXISTS order_items (
    order_item_id INTEGER NOT NULL PRIMARY KEY,
    order_id      INTEGER NOT NULL REFERENCES orders (order_id),
    product_id    INTEGER NOT NULL REFERENCES products (product_id),
    quantity      INTEGER NOT NULL
);

INSERT INTO customers (customer_id, name, city, country, signed_up_on)
SELECT v.id, v.name, v.city, v.country, TO_DATE(v.signed_up_on)
FROM (VALUES
    (1,  'Contoso B.V.',          'Amsterdam',     'Netherlands', '2023-02-11'),
    (2,  'Fabrikam Inc.',         'Seattle',       'USA',         '2023-03-05'),
    (3,  'Northwind Retail',      'Hamburg',       'Germany',     '2023-04-19'),
    (4,  'Litware, Inc.',         'Denver',        'USA',         '2023-06-01'),
    (5,  'Wide World Importers',  'London',        'UK',          '2023-07-23'),
    (6,  'Tailspin Traders',      'Auckland',      'New Zealand', '2023-09-14'),
    (7,  'Proseware, Inc.',       'San Francisco', 'USA',         '2024-01-08'),
    (8,  'Alpine Ski Haus',       'Innsbruck',     'Austria',     '2024-02-27'),
    (9,  'Coho Winery',           'Napa',          'USA',         '2024-05-03'),
    (10, 'Margie''s Travel',      'Sydney',        'Australia',   '2024-08-16'),
    (11, 'Adventure Works',       'Bothell',       'USA',         '2024-10-02'),
    (12, 'Blue Yonder Airlines',  'Paris',         'France',      '2025-01-20')
) AS v (id, name, city, country, signed_up_on)
WHERE NOT EXISTS (SELECT 1 FROM customers);

INSERT INTO products (product_id, name, category, unit_price)
SELECT v.id, v.name, v.category, v.unit_price
FROM (VALUES
    (1, 'Trail Shoes',   'Footwear',    89.00),
    (2, 'Rain Jacket',   'Outerwear',  149.50),
    (3, 'Wool Socks',    'Accessories', 12.00),
    (4, 'Day Pack',      'Bags',        65.00),
    (5, 'Head Torch',    'Accessories', 34.99),
    (6, 'Down Vest',     'Outerwear',  119.00),
    (7, 'Water Bottle',  'Accessories', 18.50),
    (8, 'Hiking Poles',  'Equipment',   79.00)
) AS v (id, name, category, unit_price)
WHERE NOT EXISTS (SELECT 1 FROM products);

-- 240 orders spread over 2025, cycling through customers and statuses.
INSERT INTO orders (order_id, customer_id, order_date, status, total_amount)
SELECT
    g,
    ((g - 1) % 12) + 1,
    DATEADD(day, (g * 37) % 334, TO_DATE('2025-01-01')),
    CASE WHEN g % 11 = 0 THEN 'Cancelled' WHEN g % 5 = 0 THEN 'Pending' ELSE 'Shipped' END,
    ROUND(40 + (g * 53) % 460 + (g % 7) * 0.25, 2)
FROM (SELECT ROW_NUMBER() OVER (ORDER BY SEQ4()) AS g FROM TABLE(GENERATOR(ROWCOUNT => 240))) AS s
WHERE NOT EXISTS (SELECT 1 FROM orders);

INSERT INTO order_items (order_item_id, order_id, product_id, quantity)
SELECT (o - 1) * 2 + k + 1, o, ((o + k) % 8) + 1, ((o + k) % 4) + 1
FROM (SELECT ROW_NUMBER() OVER (ORDER BY SEQ4()) AS o FROM TABLE(GENERATOR(ROWCOUNT => 240))) AS s
CROSS JOIN (VALUES (0), (1)) AS i (k)
WHERE NOT EXISTS (SELECT 1 FROM order_items);

-- ---------------------------------------------------------------- live test views

-- Each order's date at 23:30, without a time zone and at UTC-5 (already the next day in UTC),
-- so grouping by month/year shows whose clock Snowflake uses.
CREATE OR REPLACE VIEW SALES_EXTRA.order_times COPY GRANTS AS
SELECT
    order_id,
    TO_TIMESTAMP_NTZ(TO_VARCHAR(order_date, 'YYYY-MM-DD') || ' 23:30:00', 'YYYY-MM-DD HH24:MI:SS') AS placed_at,
    TO_TIMESTAMP_TZ(TO_VARCHAR(order_date, 'YYYY-MM-DD') || ' 23:30:00 -05:00', 'YYYY-MM-DD HH24:MI:SS TZH:TZM') AS placed_at_tz
FROM PUBLIC.orders;

-- Dates around today, evaluated when queried so relative date filters always have rows. The
-- *_offset columns say how far each row is from now: the tests work out the expected rows from them.
CREATE OR REPLACE VIEW SALES_EXTRA.live_dates COPY GRANTS AS
SELECT
    d.day_offset,
    DATEDIFF(month, CURRENT_DATE(), DATEADD(day, d.day_offset, CURRENT_DATE())) AS month_offset,
    24 * d.day_offset + 12 AS hour_offset,
    -- day_offset days from today: the date, and noon on it
    CAST(DATEADD(day, d.day_offset, CURRENT_DATE()) AS DATE) AS on_date,
    DATEADD(hour, 24 * d.day_offset + 12, CAST(CURRENT_DATE() AS TIMESTAMP_NTZ)) AS noon_ntz,
    CAST(DATEADD(hour, 24 * d.day_offset + 12, CAST(CURRENT_DATE() AS TIMESTAMP_NTZ)) AS TIMESTAMP_TZ) AS noon_tz,
    -- hour_offset hours from now
    CAST(DATEADD(hour, 24 * d.day_offset + 12, CURRENT_TIMESTAMP()) AS TIMESTAMP_NTZ) AS at_ntz,
    CAST(DATEADD(hour, 24 * d.day_offset + 12, CURRENT_TIMESTAMP()) AS TIMESTAMP_TZ) AS at_tz
FROM (VALUES
    (-400), (-91), (-90), (-45), (-31), (-20), (-11), (-10), (-8), (-7), (-3), (-2), (-1),
    (0), (1), (2), (5), (6), (7), (9), (10), (20), (31), (45), (89), (90), (400)
) AS d (day_offset);
