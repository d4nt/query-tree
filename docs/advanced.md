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
  columns, Join (the first input's order, else the second's) or Extract value after it. A
  Summarise or Append sets its own order, and a Select columns that leaves out a sort column
  keeps only the sort columns before it (none if it leaves out the first), so put the Sort after
  those nodes.
- **Summarise** groups rows and calculates counts, totals, averages, medians, minimums and
  maximums (dates can be grouped by month number or year). The median ignores empty values and
  averages the two middle values when a group has an even number of them (PostgreSQL's
  `percentile_cont(0.5)`; SQL Server and MySQL compute the same with window functions, so MySQL
  needs 8.0 or later).
- **Extract value** pulls part of a text value into a new column, for example from the beginning,
  a character position or the first occurrence of some text, up to the end, a length or the next
  occurrence of some text.

**Charts**

- **Bar chart**, **Line chart** and **Pie chart** show their input as a chart: choose the
  horizontal-axis (or label) column and the value columns to plot. Make the chart the report
  output so it appears on the report page above the results table.
