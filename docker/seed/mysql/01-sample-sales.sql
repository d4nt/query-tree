-- Sample "sales" schema for MySQL: the same tables and rows as
-- docker/seed/postgres/01-sample-sales.sql, so reports give the same answers on every
-- database. Loaded automatically by the mysql service in docker-compose.yml on first start
-- (docker-entrypoint-initdb.d runs it in the MYSQL_DATABASE database, `querytree`).
-- Deterministic data: no RAND() so row counts and totals are stable.

CREATE TABLE customers (
    customer_id   INT AUTO_INCREMENT PRIMARY KEY,
    name          VARCHAR(100) NOT NULL,
    city          VARCHAR(100) NOT NULL,
    country       VARCHAR(100) NOT NULL,
    signed_up_on  DATE NOT NULL
);

CREATE TABLE products (
    product_id    INT AUTO_INCREMENT PRIMARY KEY,
    name          VARCHAR(100) NOT NULL,
    category      VARCHAR(100) NOT NULL,
    unit_price    DECIMAL(10, 2) NOT NULL
);

CREATE TABLE orders (
    order_id      INT AUTO_INCREMENT PRIMARY KEY,
    customer_id   INT NOT NULL,
    order_date    DATE NOT NULL,
    status        VARCHAR(20) NOT NULL,
    total_amount  DECIMAL(12, 2) NOT NULL,
    CONSTRAINT fk_orders_customer FOREIGN KEY (customer_id) REFERENCES customers (customer_id)
);

CREATE TABLE order_items (
    order_item_id INT AUTO_INCREMENT PRIMARY KEY,
    order_id      INT NOT NULL,
    product_id    INT NOT NULL,
    quantity      INT NOT NULL,
    CONSTRAINT fk_order_items_order FOREIGN KEY (order_id) REFERENCES orders (order_id),
    CONSTRAINT fk_order_items_product FOREIGN KEY (product_id) REFERENCES products (product_id)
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
WITH RECURSIVE seq (g) AS (SELECT 1 UNION ALL SELECT g + 1 FROM seq WHERE g < 240)
SELECT
    ((g - 1) % 12) + 1,
    DATE_ADD(DATE '2025-01-01', INTERVAL ((g * 37) % 334) DAY),
    CASE WHEN g % 11 = 0 THEN 'Cancelled' WHEN g % 5 = 0 THEN 'Pending' ELSE 'Shipped' END,
    ROUND((40 + (g * 53) % 460) + ((g % 7) * 0.25), 2)
FROM seq
ORDER BY g;

INSERT INTO order_items (order_id, product_id, quantity)
WITH RECURSIVE seq (o) AS (SELECT 1 UNION ALL SELECT o + 1 FROM seq WHERE o < 240)
SELECT o, ((o + k) % 8) + 1, ((o + k) % 4) + 1
FROM seq CROSS JOIN (SELECT 0 AS k UNION ALL SELECT 1) AS ks
ORDER BY o, k;
