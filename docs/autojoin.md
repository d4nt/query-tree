# Auto-join and the database model

When you pick a table, in the wizard or in the builder, QueryTree lists the tables it can join
to it. One click brings in the related table's columns, joined on the right key.

Related tables are shown in both directions:

- **many : 1** (a *parent* table): each row has one related row. Picking `orders` offers
  `customers`, because each order has one customer. The number of rows stays the same, and each
  row gains the parent's columns.
- **1 : many** (a *child* table): each row may have many related rows. Picking `orders` offers
  `order_items`, and each order then appears once per order line. Use this on purpose, for example
  before a Summarise that totals the lines.

![Wizard step 1 offering customers (many : 1) and order_items (1 : many)](images/wizard-table.png)

## The database model

Each database's **Database model** tab lists its tables and columns, the primary key (`PK`) and
foreign keys (`FK`, with the column they point to), and the related tables QueryTree will
suggest. Use it to check why a join is, or isn't, offered.

![The Database model tab for the orders table](images/database-model.png)

## How QueryTree finds relationships

There are two ways to tell QueryTree how your tables join.

### Foreign keys

The most reliable way is a foreign key constraint. With these two tables, QueryTree offers
`users` from `orders` (many : 1) and `orders` from `users` (1 : many):

```sql
create table users
(
  id         int not null primary key,
  first_name varchar(250) null,
  last_name  varchar(250) null
);

create table orders
(
  id         int not null primary key,
  orderer    int not null,
  order_date date null,
  total      decimal null,
  constraint orders_users_fk foreign key (orderer) references users (id)
);
```

Foreign keys to compound (multi-column) keys are not supported.

### Naming convention

Without a foreign key, QueryTree also looks for columns that:

- are not the primary key,
- are not already part of a foreign key, and
- are named after another table followed by `_id` or `id` (not case-sensitive).

Such a column joins to the first column of the table it names (usually its primary key). With
these tables, `orders.usersid` joins to `users.id` even though there is no foreign key:

```sql
create table users  (id int not null primary key, first_name varchar(250) null);
create table orders (id int not null primary key, usersid int not null, order_date date null);
```

## Caching

QueryTree reads your database's structure the first time it's needed and caches it for an hour.
If you edit the connection to use another server, database or user name (or another SSH server, or
Snowflake account settings), the structure is read again straight away. If you change the structure
itself and want to see the change straight away, restart QueryTree.
