-- 001: initial schema.
-- Money is stored as INTEGER minor units (centavos). Stock quantities as INTEGER base units (pcs / g / ml).
-- Timestamps are ISO-8601 text with offset (local time). business_date is the shop's local day, 'yyyy-MM-dd'.
-- Rows that other rows point to are never deleted; they are archived with is_active = 0.

CREATE TABLE settings (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);

CREATE TABLE categories (
    id         INTEGER PRIMARY KEY,
    name       TEXT    NOT NULL,
    sort_order INTEGER NOT NULL DEFAULT 0,
    is_active  INTEGER NOT NULL DEFAULT 1
);

-- Things the shop buys and keeps: coffee beans (g), milk (ml), cups (pcs), packaged snacks (pcs).
CREATE TABLE stock_items (
    id              INTEGER PRIMARY KEY,
    name            TEXT    NOT NULL,
    unit            TEXT    NOT NULL CHECK (unit IN ('pcs', 'g', 'ml')),
    pack_name       TEXT,                 -- e.g. 'box' (optional)
    pack_size       INTEGER CHECK (pack_size IS NULL OR pack_size > 0), -- base units per pack, e.g. 1000 (ml)
    low_stock_level INTEGER NOT NULL DEFAULT 0,
    is_active       INTEGER NOT NULL DEFAULT 1,
    created_at      TEXT    NOT NULL
);

-- The tiles on the sell screen.
CREATE TABLE menu_items (
    id                      INTEGER PRIMARY KEY,
    category_id             INTEGER REFERENCES categories (id),
    name                    TEXT    NOT NULL,
    sort_order              INTEGER NOT NULL DEFAULT 0,
    -- Set when the item is "sold as-is" (packaged snack): it is its own stock item.
    sold_as_is_stock_item_id INTEGER REFERENCES stock_items (id),
    is_active               INTEGER NOT NULL DEFAULT 1,
    created_at              TEXT    NOT NULL
);

-- Every menu item has at least one size. A single-size item has one size with name ''.
CREATE TABLE menu_item_sizes (
    id           INTEGER PRIMARY KEY,
    menu_item_id INTEGER NOT NULL REFERENCES menu_items (id),
    name         TEXT    NOT NULL DEFAULT '',
    price_minor  INTEGER NOT NULL CHECK (price_minor >= 0),
    sort_order   INTEGER NOT NULL DEFAULT 0,
    is_active    INTEGER NOT NULL DEFAULT 1
);

-- What one serving of a size uses up.
CREATE TABLE recipe_lines (
    size_id       INTEGER NOT NULL REFERENCES menu_item_sizes (id),
    stock_item_id INTEGER NOT NULL REFERENCES stock_items (id),
    quantity      INTEGER NOT NULL CHECK (quantity > 0),
    PRIMARY KEY (size_id, stock_item_id)
);

CREATE TABLE sales (
    id                    INTEGER PRIMARY KEY,
    created_at            TEXT    NOT NULL,
    business_date         TEXT    NOT NULL,
    subtotal_minor        INTEGER NOT NULL,
    discount_kind         TEXT    CHECK (discount_kind IS NULL OR discount_kind IN ('senior', 'pwd')),
    discount_percent      INTEGER NOT NULL DEFAULT 0,
    discount_minor        INTEGER NOT NULL DEFAULT 0,
    total_minor           INTEGER NOT NULL,
    payment_method        TEXT    NOT NULL CHECK (payment_method IN ('cash', 'gcash')),
    amount_tendered_minor INTEGER NOT NULL,
    change_minor          INTEGER NOT NULL DEFAULT 0,
    payment_reference     TEXT,           -- GCash reference number (optional)
    status                TEXT    NOT NULL DEFAULT 'completed' CHECK (status IN ('completed', 'voided')),
    voided_at             TEXT,
    void_reason           TEXT
);
CREATE INDEX ix_sales_business_date ON sales (business_date);

-- Names and prices are copied at the time of sale so history never changes when the menu does.
CREATE TABLE sale_lines (
    id               INTEGER PRIMARY KEY,
    sale_id          INTEGER NOT NULL REFERENCES sales (id),
    size_id          INTEGER REFERENCES menu_item_sizes (id),
    item_name        TEXT    NOT NULL,
    size_name        TEXT    NOT NULL DEFAULT '',
    unit_price_minor INTEGER NOT NULL,
    quantity         INTEGER NOT NULL CHECK (quantity > 0),
    line_total_minor INTEGER NOT NULL
);
CREATE INDEX ix_sale_lines_sale ON sale_lines (sale_id);

-- Every change to stock. Current stock = SUM(quantity_delta).
CREATE TABLE stock_movements (
    id             INTEGER PRIMARY KEY,
    stock_item_id  INTEGER NOT NULL REFERENCES stock_items (id),
    quantity_delta INTEGER NOT NULL,
    kind           TEXT    NOT NULL CHECK (kind IN ('sale', 'void', 'restock', 'count', 'adjustment')),
    sale_id        INTEGER REFERENCES sales (id),
    note           TEXT,
    created_at     TEXT    NOT NULL
);
CREATE INDEX ix_stock_movements_item ON stock_movements (stock_item_id);
CREATE INDEX ix_stock_movements_sale ON stock_movements (sale_id);

-- End-of-day cash count: what should be in the drawer vs. what was counted.
CREATE TABLE cash_counts (
    id                  INTEGER PRIMARY KEY,
    business_date       TEXT    NOT NULL,
    opening_float_minor INTEGER NOT NULL,
    expected_minor      INTEGER NOT NULL,
    counted_minor       INTEGER NOT NULL,
    note                TEXT,
    created_at          TEXT    NOT NULL
);
CREATE INDEX ix_cash_counts_date ON cash_counts (business_date);
