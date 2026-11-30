-- Sample "sales" schema for local development and the SPA end-to-end tests.
-- Loaded automatically by the postgres service in docker-compose.yml on first start
-- (docker-entrypoint-initdb.d). Deterministic data: no random() so row counts are stable.

CREATE TABLE customers (
    customer_id   SERIAL PRIMARY KEY,
    name          TEXT NOT NULL,
    city          TEXT NOT NULL,
    country       TEXT NOT NULL,
    signed_up_on  DATE NOT NULL
);

CREATE TABLE products (
    product_id    SERIAL PRIMARY KEY,
    name          TEXT NOT NULL,
    category      TEXT NOT NULL,
    unit_price    NUMERIC(10, 2) NOT NULL
);

CREATE TABLE orders (
    order_id      SERIAL PRIMARY KEY,
    customer_id   INTEGER NOT NULL REFERENCES customers (customer_id),
    order_date    DATE NOT NULL,
    status        TEXT NOT NULL,
    total_amount  NUMERIC(12, 2) NOT NULL
);

CREATE TABLE order_items (
    order_item_id SERIAL PRIMARY KEY,
    order_id      INTEGER NOT NULL REFERENCES orders (order_id),
    product_id    INTEGER NOT NULL REFERENCES products (product_id),
    quantity      INTEGER NOT NULL
);

INSERT INTO customers (name, city, country, signed_up_on) VALUES
    ('Contoso B.V.',          'Amsterdam',     'Netherlands', '2023-02-11'),
    ('Fabrikam Inc.',         'Seattle',       'USA',         '2023-03-05'),
    ('Northwind Retail',      'Hamburg',       'Germany',     '2023-04-19'),
    ('Litware, Inc.',         'Denver',        'USA',         '2023-06-01'),
    ('Wide World Importers',  'London',        'UK',          '2023-07-23'),
    ('Tailspin Traders',      'Auckland',      'New Zealand', '2023-09-14'),
    ('Proseware, Inc.',       'San Francisco', 'USA',         '2024-01-08'),
    ('Alpine Ski Haus',       'Innsbruck',     'Austria',     '2024-02-27'),
    ('Coho Winery',           'Napa',          'USA',         '2024-05-03'),
    ('Margie''s Travel',      'Sydney',        'Australia',   '2024-08-16'),
    ('Adventure Works',       'Bothell',       'USA',         '2024-10-02'),
    ('Blue Yonder Airlines',  'Paris',         'France',      '2025-01-20');

INSERT INTO products (name, category, unit_price) VALUES
    ('Trail Shoes',   'Footwear',    89.00),
    ('Rain Jacket',   'Outerwear',  149.50),
    ('Wool Socks',    'Accessories', 12.00),
    ('Day Pack',      'Bags',        65.00),
    ('Head Torch',    'Accessories', 34.99),
    ('Down Vest',     'Outerwear',  119.00),
    ('Water Bottle',  'Accessories', 18.50),
    ('Hiking Poles',  'Equipment',   79.00);

-- 240 orders spread over 2025, cycling through customers and statuses.
INSERT INTO orders (customer_id, order_date, status, total_amount)
SELECT
    ((g - 1) % 12) + 1,
    DATE '2025-01-01' + ((g * 37) % 334),
    CASE WHEN g % 11 = 0 THEN 'Cancelled' WHEN g % 5 = 0 THEN 'Pending' ELSE 'Shipped' END,
    ROUND((40 + (g * 53) % 460)::numeric + ((g % 7) * 0.25), 2)
FROM generate_series(1, 240) AS g;

INSERT INTO order_items (order_id, product_id, quantity)
SELECT o, ((o + k) % 8) + 1, ((o + k) % 4) + 1
FROM generate_series(1, 240) AS o, generate_series(0, 1) AS k;
