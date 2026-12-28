CREATE TABLE orders
(
    id         uuid PRIMARY KEY,
    phone      text        NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);
