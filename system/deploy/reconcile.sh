#!/bin/sh
# Do the books of Ordering, Inventory and Payment tell the same story? (Lab 33) Runs inside a PostgreSQL pod that has all three databases.
# Customers go on ordering meanwhile. So the ORDER of the questions matters: first what follows from an order, then the orders.
set -eu
ask() { psql -U postgres -d "$1" -qtA -v ON_ERROR_STOP=1 -c "$2"; }
folder=$(mktemp -d); trap 'rm -rf "$folder"' EXIT; chmod 755 "$folder"
now=$(ask postgres "SELECT now()")
ask inventory "COPY (SELECT order_id, released FROM reservations) TO STDOUT" > "$folder/reservations"
ask payment "COPY (SELECT order_id, amount, approved FROM payments) TO STDOUT" > "$folder/payments"
psql -U postgres -d ordering -qtA -F ' ' -v ON_ERROR_STOP=1 <<SQL
CREATE TEMP TABLE reservations (order_id uuid PRIMARY KEY, released boolean);
CREATE TEMP TABLE payments (order_id uuid PRIMARY KEY, amount numeric, approved boolean);
\copy reservations FROM '$folder/reservations'
\copy payments FROM '$folder/payments'
ANALYZE reservations; ANALYZE payments;
CREATE TEMP TABLE findings AS
WITH o AS (SELECT *, CASE WHEN installment_months > 0 THEN ceil(total * 0.3) ELSE total END AS due FROM orders)
SELECT 'reserved, but no such order' AS problem, r.order_id FROM reservations r
  WHERE NOT released AND NOT EXISTS (SELECT 1 FROM orders WHERE id = r.order_id) AND NOT EXISTS (SELECT 1 FROM checkouts c WHERE c.order_id = r.order_id)
UNION ALL SELECT 'charged, but no such order', p.order_id FROM payments p WHERE approved AND NOT EXISTS (SELECT 1 FROM orders WHERE id = p.order_id)
UNION ALL SELECT 'ordered, but nothing is reserved', o.id FROM o LEFT JOIN reservations r ON r.order_id = o.id
  WHERE o.placed_at < timestamptz '$now' AND o.status <> 'Cancelled' AND coalesce(r.released, true)
UNION ALL SELECT 'confirmed, but not charged', o.id FROM o LEFT JOIN payments p ON p.order_id = o.id
  WHERE o.settled_at < timestamptz '$now' AND o.status = 'Confirmed' AND NOT coalesce(p.approved, false)
UNION ALL SELECT 'charged another amount', o.id FROM o JOIN payments p ON p.order_id = o.id WHERE p.approved AND p.amount <> o.due
UNION ALL SELECT 'cancelled, but charged', o.id FROM o JOIN payments p ON p.order_id = o.id WHERE p.approved AND o.status = 'Cancelled'
UNION ALL SELECT 'cancelled, but still reserved', o.id FROM o JOIN reservations r ON r.order_id = o.id
  WHERE NOT r.released AND o.status = 'Cancelled' AND o.settled_at < timestamptz '$now' - interval '1 minute'
UNION ALL SELECT 'waiting for more than two minutes', o.id FROM o
  WHERE o.status = 'Pending' AND o.installment_months = 0 AND o.placed_at < timestamptz '$now' - interval '2 minutes';
SELECT (SELECT count(*) FROM orders) || ' orders, ' || (SELECT count(*) FROM reservations) || ' reservations, ' || (SELECT count(*) FROM payments) || ' payments.';
SELECT CASE WHEN count(*) = 0 THEN 'The books agree.' ELSE count(*) || ' differences:' END FROM findings;
SELECT '  ' || count(*) || ' x ' || problem || ', for example ' || min(order_id::text) FROM findings GROUP BY problem ORDER BY count(*) DESC;
SQL
