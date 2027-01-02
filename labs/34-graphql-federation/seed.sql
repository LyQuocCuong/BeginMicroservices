-- Three databases, one for each service. Made once, when the container starts for the first time.
CREATE DATABASE catalog;
CREATE DATABASE ordering;
CREATE DATABASE inventory;

\c catalog
CREATE TABLE products (id int PRIMARY KEY, name text NOT NULL, category text NOT NULL, price numeric(12, 2) NOT NULL);
INSERT INTO products
SELECT id, 'Product ' || id, (ARRAY['audio', 'kitchen', 'garden', 'books'])[id % 4 + 1], 5 + (id * 37 % 400)
FROM generate_series(1, 2000) id;
CREATE INDEX ON products (category, id);

\c inventory
CREATE TABLE stock (product_id int PRIMARY KEY, available int NOT NULL);
INSERT INTO stock SELECT id, id * 13 % 200 FROM generate_series(1, 2000) id;

\c ordering
CREATE TABLE orders (id int PRIMARY KEY, customer_id int NOT NULL, placed_at timestamptz NOT NULL, status text NOT NULL);
-- 2,000 customers with 10 orders each, 3 lines in each order.
INSERT INTO orders
SELECT id, id % 2000 + 1, timestamptz '2026-12-01 00:00Z' + id * interval '1 minute', (ARRAY['Shipped', 'Confirmed', 'Delivered'])[id % 3 + 1]
FROM generate_series(1, 20000) id;
CREATE INDEX ON orders (customer_id, id);
CREATE TABLE order_lines (order_id int NOT NULL, product_id int NOT NULL, quantity int NOT NULL, unit_price numeric(12, 2) NOT NULL, PRIMARY KEY (order_id, product_id));
INSERT INTO order_lines
SELECT o, product, 1 + line, 5 + (product * 37 % 400)
FROM generate_series(1, 20000) o, generate_series(0, 2) line, LATERAL (SELECT (o * 7 + o / 2000 * 131 + line * 613) % 2000 + 1 AS product) p;
-- 10 products that are often bought together with each product. "Together" goes in circles, as it does in real life.
CREATE TABLE bought_together (product_id int NOT NULL, other_id int NOT NULL, times int NOT NULL, PRIMARY KEY (product_id, other_id));
INSERT INTO bought_together
SELECT id, (id * 3 + n * 191) % 2000 + 1, 100 - n
FROM generate_series(1, 2000) id, generate_series(1, 11) n
WHERE (id * 3 + n * 191) % 2000 + 1 <> id
ON CONFLICT DO NOTHING;
DELETE FROM bought_together WHERE times < 90;
ANALYZE;
