# Building reports

A report belongs to one database connection. Open the database from **My databases** to see its
reports. Click **New report** to build one with the **guided wizard** or the
[visual node builder](advanced.md).

![A database's Reports tab, with two reports](images/connection-reports.png)

The list shows each report's author, when it last changed and whether it's scheduled. **All**,
**Mine** and **Scheduled** filter it, and **Run** opens a report straight away.

## The guided wizard

The wizard builds a report in four steps. The bar at the top always shows how many rows the
report returns so far, so you can see the effect of each choice before you save.

Give the report a name at the top right. **Save as draft** saves it at any point.

### 1. Table

Pick the table to start from. QueryTree then lists the tables it can join to it (see
[Auto-join](autojoin.md)). Tick any whose columns you want too:

- **many : 1** tables add details for each row, for example the customer of each order.
- **1 : many** tables repeat each row once per related row, for example once per order line.

![Wizard step 1](images/wizard-table.png)

### 2. Columns

Choose the columns to include, from the starting table and from each related table. **All** and
**None** select or clear a whole table.

![Wizard step 2](images/wizard-columns.png)

### 3. Filter, sort & summarise

- **Filters**: only rows that meet *all* the conditions are kept. The operators depend on the
  column type: equals, greater/less than, empty / not empty, and for dates relative ranges such as
  *in the last 7 days*, *this month* or *in the next N days*. Columns that hold only a time of day
  have no relative ranges; compare them with a time such as `09:30`. *In the last / next 24 hours*
  is counted from this moment, and a date without a time counts as midnight: on such a column
  *in the next 24 hours* finds tomorrow's rows but not today's. Use *in the next N days* with 1 for
  today's.
- **Summarise (group by)**: turns many rows into one row per group. Add a grouping and one or
  more calculations: count, total, average, median, minimum or maximum. Total, average and median
  need a number column. The median is the middle value of each group, ignoring empty values; with
  an even number of values it is the average of the two middle ones. Median on MySQL needs
  MySQL 8.0 or later. A date can be grouped by its exact value, its year, or its month. The month is the month
  number (1–12), with no year, so group by year as well when the data covers more than one year.
  If you group without a calculation, a row count is added for you.
- **Sort results** by one or more columns, ascending or descending.

![Wizard step 3](images/wizard-filter-summarise.png)

### 4. Review

Check the summary and the results, add a description (shown to people who open the report), then
click **Save & view report**.

![Wizard step 4](images/wizard-review.png)

Wizard reports open in the wizard again when you edit them. **Switch to visual builder** (top
right) turns the report into a node graph you can keep working on in the builder. This button
doesn't appear when the visual builder is turned off (`AllowAdvancedQuery: false`, see
[Customizing](customizing.md)).

## The report page

Opening a report runs it against the database and shows the results: a chart if the report ends in
one, then a table you can search, sort by any column and page through.

![A report page with a table of results](images/report.png)

From the report page you can:

- **Edit report**: opens the wizard or the builder, whichever the report was made with.
- **Schedule & email**: see [Scheduling reports](scheduling.md).
- **Export Excel**: downloads all the results as an `.xlsx` file. Numbers, dates and times are real
  Excel values you can sort and sum. Exceptions, kept as text: numbers with more than 15 digits before the
  decimal point, and dates before 1 March 1900. Date-times that carry a time zone offset are shown in UTC.
- **Run now**: runs the report again.
- **⋯ → Delete report**: deletes the report and its email schedule, for everyone.

Who can do what depends on your role on the database: see [Sharing](sharing.md).
