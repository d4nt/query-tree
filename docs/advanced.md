# The visual node builder

The visual builder is for reports the [guided wizard](reports.md) can't make. You build a query
as a flow of **nodes** on a canvas: each node takes rows from the node before it, does one thing
to them, and passes the result on. You can join tables in any direction, stack results from
several branches, filter in several stages, and finish with a chart.

![The visual node builder](images/builder.png)

## Turning it off

The builder is on by default, and new reports still start in the wizard. To turn the builder off
(for example so everyone uses the wizard), set `Customization:AllowAdvancedQuery` to `false` (see
[Customizing](customizing.md)), or set the environment variable
`Customization__AllowAdvancedQuery=false`.

While it's on:

- the **Visual node builder** card on each database's Reports tab opens the builder. When the
  builder is off, the card is greyed out, and **New report** always opens the wizard;
- the wizard has a **Switch to visual builder** button, which carries the report across;
- reports built in the builder open in the builder when you edit them.

## The canvas

- **Palette (left).** Drag a node onto the canvas, or click one to add it after the selected
  node. The **Tables** list at the bottom adds a Data table node for that table.
- **Connections.** Drag from a node's right-hand port to another node's left-hand port. Select a
  connection or a node and press **Delete** to remove it.
- **Inspector (right).** Click a node to edit its settings. The inspector also shows the SQL that
  this step generates, and lists any problems that need fixing before the report can run.
- **Preview.** **Run query** (or **Ctrl/⌘ + Enter**) runs the report and shows the results, or the
  chart, under the canvas. **Preview** in the inspector shows the results of the selected node.
- **Report output.** The node marked *Report output* is what the report shows. Select another
  node and choose **Use as output** to change it.
- **Preview SQL** (top bar) shows the whole query QueryTree will run. It's read-only: change the
  nodes to change it.
- **Save report** (or **Ctrl/⌘ + S**) asks for a name and an optional description.

![The generated SQL for a report](images/builder-sql.png)

## The nodes

**Starting points**

- **Data table** loads the rows of one table. When you select it, the inspector offers
  **Add a related table**: one click adds the related table and a Join wired on its key (see
  [Auto-join](autojoin.md)).
- **Append (stack)** stacks the rows of two or more inputs into one list (`UNION ALL`). Columns are
  matched by name. By default only the columns all inputs share are kept; tick *include all
  columns* to keep the rest too.

**Transform**

- **Join** combines two inputs on matching columns: inner, left, right or full join. A **cross
  join** has no columns to match: it pairs every row of the first input with every row of the
  second, so its result has as many rows as the two inputs multiplied together.
- **Filter** keeps only the rows that meet all its conditions. A condition can compare a column
  with a value or with another column, and can match case. Put several Filters into an Append to
  get *or* logic.
- **Select columns** chooses which columns to keep, in what order, and what to call them. When you
  tick or untick a column, the nodes after it keep pointing at the same columns.
- **Sort** orders rows by one or more columns. The order carries on through any Filter, Select
  columns, Join (the first input's order, else the second's) or Extract value after it, even if a
  Select columns leaves out the column you sorted by. A Summarise or Append sets its own order, so
  put the Sort after those nodes.
- **Summarise** groups rows and calculates counts, totals, averages, medians, minimums and
  maximums (dates can be grouped by month number or year). The median ignores empty values and
  averages the two middle values when a group has an even number of them (PostgreSQL's
  `percentile_cont(0.5)`; SQL Server and MySQL compute the same with window functions, so MySQL
  needs 8.0 or later).
- **Extract value** pulls part of a text value into a new column, for example from the beginning,
  a character position or the first occurrence of some text, up to the end, a length or the next
  occurrence of some text.

**Charts**

Each chart shows its input: choose the horizontal-axis (or label) column and the value columns to
plot. Make the chart the report output so it appears on the report page above the results table.

- **Bar chart** draws one bar per row and value.
- **Line chart** joins the values in order of the horizontal axis.
- **Area chart** is a line chart filled down to the axis. With several values, choose **Stacked** (the
  areas add up to a total, for parts of a whole) or **Overlapping** (each starts at zero, to compare
  them).
- **Scatter chart** plots numbers against each other, one point per row and value. Its horizontal
  axis is a column of numbers, and **Colour points by** can colour the points by a column of
  categories: with more than eight, the seven most common keep a colour and the rest are shown as
  *Other*. Rows without a number on either axis are left out.
- **Box plot** compares how the numbers in each group are spread out, such as order values per
  status. Connect it to the rows themselves (no Summarise needed), and choose the column to **group
  by** and the **values to summarise**. Each group gets a box from its lower to its upper quartile (the
  middle half of its values) with a line at the median, and whiskers that reach its minimum and
  maximum; outliers are not drawn separately. The database calculates these over every row that
  reaches the chart, and the results table lists them. Empty values are ignored, and a quartile that
  falls between two values is interpolated, as PostgreSQL's `percentile_cont` does. MySQL needs 8.0
  or later.
- **Pie chart** shows each row's share of the total of one value.

A chart is drawn from the first 2,000 rows of the report (200 in the preview), in order of the
horizontal axis. The report page says when there are more: add a Filter or Summarise before the chart
to plot everything. For a box plot those rows are the groups, each calculated from all of its values.

![An area chart of the average and maximum order per month, overlapping](images/chart-area.png)

![A scatter chart of units sold against price, coloured by product category](images/chart-scatter.png)

![A box plot of order values by order status](images/chart-box-plot.png)
