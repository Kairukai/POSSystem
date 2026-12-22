-- 003: shop expenses per month (rent, utilities, supplies, …) for the end-of-month report.
-- month is the calendar month the expense belongs to, 'yyyy-MM'.

CREATE TABLE expenses (
    id           INTEGER PRIMARY KEY,
    month        TEXT    NOT NULL,
    name         TEXT    NOT NULL,
    amount_minor INTEGER NOT NULL CHECK (amount_minor > 0),
    created_at   TEXT    NOT NULL
);

CREATE INDEX ix_expenses_month ON expenses (month);
