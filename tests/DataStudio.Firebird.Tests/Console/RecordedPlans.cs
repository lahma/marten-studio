namespace DataStudio.Firebird.Tests.Console;

/// <summary>
/// The explained plans Firebird 3.0.14, 4.0.7 and 5.0.4 gave, through the provider 10.3.4, recorded from a live server: the plan reading is tested over what a
/// server writes, not over what it is thought to write.
/// </summary>
internal static class RecordedPlans
{
    /// <summary>Every recorded plan: the server's version, what was asked, and the plan.</summary>
    public static IReadOnlyList<(string Version, string Case, string Plan)> All { get; } =
    [
        ("3.0.14", "full scan",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Full Scan
            """),
        ("3.0.14", "unique index",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY2" Unique Scan
            """),
        ("3.0.14", "index range bitmap",
            """
            Select Expression
                -> Filter
                    -> Table "T_BIG" Access By ID
                        -> Bitmap
                            -> Index "IX_BIG_K" Range Scan (lower bound: 1/1, upper bound: 1/1)
            """),
        ("3.0.14", "two bitmaps and/or",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap And
                            -> Bitmap Or
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (upper bound: 1/1)
                            -> Bitmap
                                -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("3.0.14", "sort",
            """
            Select Expression
                -> Sort (record length: 454, key length: 208)
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("3.0.14", "order by index",
            """
            Select Expression
                -> Table "T_BIG" Access By ID
                    -> Index "IX_BIG_K" Full Scan
            """),
        ("3.0.14", "hash join",
            """
            Select Expression
                -> Filter
                    -> Hash Join (inner)
                        -> Table "ORDERS" as "O" Full Scan
                        -> Record Buffer (record length: 441)
                            -> Table "CUSTOMERS" as "C" Full Scan
            """),
        ("3.0.14", "nested loop",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "CUSTOMERS" as "C" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Unique Scan
                    -> Filter
                        -> Table "ORDERS" as "O" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("3.0.14", "outer join",
            """
            Select Expression
                -> Nested Loop Join (outer)
                    -> Table "CUSTOMERS" as "C" Full Scan
                    -> Filter
                        -> Table "ORDERS" as "O" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("3.0.14", "aggregate",
            """
            Select Expression
                -> Aggregate
                    -> Table "ORDERS" Access By ID
                        -> Index "IX_ORDERS_STATUS" Full Scan
            """),
        ("3.0.14", "first skip",
            """
            Select Expression
                -> First N Records
                    -> Skip N Records
                        -> Table "ORDERS" Access By ID
                            -> Index "RDB$PRIMARY2" Full Scan
            """),
        ("3.0.14", "offset fetch",
            """
            Select Expression
                -> First N Records
                    -> Skip N Records
                        -> Sort (record length: 494, key length: 408)
                            -> Table "ORDERS" Full Scan
            """),
        ("3.0.14", "union",
            """
            Select Expression
                -> Unique Sort (record length: 44, key length: 8)
                    -> Union
                        -> Table "CUSTOMERS" Full Scan
                        -> Filter
                            -> Table "ORDERS" Access By ID
                                -> Bitmap
                                    -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("3.0.14", "subquery",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" as "O" Access By ID
                        -> Bitmap And
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
                            -> Bitmap
                                -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
            Select Expression
                -> Singularity Check
                    -> Aggregate
                        -> Filter
                            -> Table "ORDERS" as "O" Access By ID
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
            Select Expression
                -> Filter
                    -> Table "CUSTOMERS" as "C" Full Scan
            """),
        ("3.0.14", "in list",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap Or
                            -> Bitmap Or
                                -> Bitmap
                                    -> Index "RDB$PRIMARY2" Unique Scan
                                -> Bitmap
                                    -> Index "RDB$PRIMARY2" Unique Scan
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Unique Scan
            """),
        ("3.0.14", "derived table",
            """
            Select Expression
                -> Filter
                    -> Aggregate
                        -> Table "ORDERS" as "X ORDERS" Access By ID
                            -> Index "RDB$FOREIGN3" Full Scan
            """),
        ("3.0.14", "recursive",
            """
            Select Expression
                -> Recursion
                    -> Filter
                        -> Table "NODE" as "R NODE" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN6" Range Scan (full match)
                    -> Filter
                        -> Table "NODE" as "R N" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN6" Range Scan (full match)
            """),
        ("3.0.14", "view",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "ORDERS" as "V_ORDERS O" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Unique Scan
                    -> Filter
                        -> Table "CUSTOMERS" as "V_ORDERS C" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Unique Scan
            """),
        ("3.0.14", "selectable procedure",
            """
            Select Expression
                -> Procedure "P_ORDERS" Scan
            """),
        ("3.0.14", "window",
            """
            Select Expression
                -> Window
                    -> Record Buffer (record length: 58)
                        -> Sort (record length: 68, key length: 20)
                            -> Window
                                -> Record Buffer (record length: 41)
                                    -> Table "ORDERS" Full Scan
            """),
        ("3.0.14", "merge-free distinct",
            """
            Select Expression
                -> Unique Sort (record length: 230, key length: 208)
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("3.0.14", "no table",
            """
            Select Expression
                -> Table "RDB$DATABASE" Full Scan
            """),
        ("3.0.14", "quoted",
            """
            Select Expression
                -> Filter
                    -> Table "Mixed Case" as "M" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY7" Unique Scan
            """),
        ("3.0.14", "full outer",
            """
            Select Expression
                -> Full Outer Join
                    -> Nested Loop Join (outer)
                        -> Table "ORDERS" as "O" Full Scan
                        -> Filter
                            -> Table "CUSTOMERS" as "C" Access By ID
                                -> Bitmap
                                    -> Index "RDB$PRIMARY1" Unique Scan
                    -> Nested Loop Join (anti)
                        -> Table "CUSTOMERS" as "C" Full Scan
                        -> Filter
                            -> Table "ORDERS" as "O" Access By ID
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("3.0.14", "merge-candidate",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "ORDERS" as "A" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Range Scan (upper bound: 1/1)
                    -> Filter
                        -> Table "ORDERS" as "B" Access By ID
                            -> Bitmap
                                -> Index "IX_ORDERS_TOTAL" Range Scan (full match)
            """),
        ("3.0.14", "first sort",
            """
            Select Expression
                -> First N Records
                    -> Sort (record length: 494, key length: 408)
                        -> Table "ORDERS" Full Scan
            """),
        ("3.0.14", "count",
            """
            Select Expression
                -> Aggregate
                    -> Table "ORDERS" Full Scan
            """),
        ("3.0.14", "in subquery",
            """
            Select Expression
                -> Filter
                    -> Filter
                        -> Table "ORDERS" Access By ID
                            -> Bitmap And
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
            Select Expression
                -> Filter
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("3.0.14", "gtt",
            """
            Select Expression
                -> Table "GTT_X" Full Scan
            """),
        ("3.0.14", "virtual",
            """
            Select Expression
                -> Table "MON$ATTACHMENTS" Full Scan
            """),
        ("3.0.14", "cross",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Table "CUSTOMERS" as "A" Full Scan
                    -> Filter
                        -> Table "CUSTOMERS" as "B" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Range Scan (lower bound: 1/1)
            """),
        ("3.0.14", "starting",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("4.0.7", "full scan",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Full Scan
            """),
        ("4.0.7", "unique index",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY2" Unique Scan
            """),
        ("4.0.7", "index range bitmap",
            """
            Select Expression
                -> Filter
                    -> Table "T_BIG" Access By ID
                        -> Bitmap
                            -> Index "IX_BIG_K" Range Scan (lower bound: 1/1, upper bound: 1/1)
            """),
        ("4.0.7", "two bitmaps and/or",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap And
                            -> Bitmap Or
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (upper bound: 1/1)
                            -> Bitmap
                                -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("4.0.7", "sort",
            """
            Select Expression
                -> Sort (record length: 454, key length: 208)
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("4.0.7", "order by index",
            """
            Select Expression
                -> Table "T_BIG" Access By ID
                    -> Index "IX_BIG_K" Full Scan
            """),
        ("4.0.7", "hash join",
            """
            Select Expression
                -> Filter
                    -> Hash Join (inner)
                        -> Table "ORDERS" as "O" Full Scan
                        -> Record Buffer (record length: 441)
                            -> Table "CUSTOMERS" as "C" Full Scan
            """),
        ("4.0.7", "nested loop",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "CUSTOMERS" as "C" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Unique Scan
                    -> Filter
                        -> Table "ORDERS" as "O" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("4.0.7", "outer join",
            """
            Select Expression
                -> Nested Loop Join (outer)
                    -> Table "CUSTOMERS" as "C" Full Scan
                    -> Filter
                        -> Table "ORDERS" as "O" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("4.0.7", "aggregate",
            """
            Select Expression
                -> Aggregate
                    -> Table "ORDERS" Access By ID
                        -> Index "IX_ORDERS_STATUS" Full Scan
            """),
        ("4.0.7", "first skip",
            """
            Select Expression
                -> First N Records
                    -> Skip N Records
                        -> Table "ORDERS" Access By ID
                            -> Index "RDB$PRIMARY2" Full Scan
            """),
        ("4.0.7", "offset fetch",
            """
            Select Expression
                -> First N Records
                    -> Skip N Records
                        -> Refetch
                            -> Sort (record length: 430, key length: 408)
                                -> Table "ORDERS" Full Scan
            """),
        ("4.0.7", "union",
            """
            Select Expression
                -> Unique Sort (record length: 44, key length: 8)
                    -> Union
                        -> Table "CUSTOMERS" Full Scan
                        -> Filter
                            -> Table "ORDERS" Access By ID
                                -> Bitmap
                                    -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("4.0.7", "subquery",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" as "O" Access By ID
                        -> Bitmap And
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
                            -> Bitmap
                                -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
            Select Expression
                -> Singularity Check
                    -> Aggregate
                        -> Filter
                            -> Table "ORDERS" as "O" Access By ID
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
            Select Expression
                -> Filter
                    -> Table "CUSTOMERS" as "C" Full Scan
            """),
        ("4.0.7", "in list",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap Or
                            -> Bitmap Or
                                -> Bitmap
                                    -> Index "RDB$PRIMARY2" Unique Scan
                                -> Bitmap
                                    -> Index "RDB$PRIMARY2" Unique Scan
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Unique Scan
            """),
        ("4.0.7", "derived table",
            """
            Select Expression
                -> Filter
                    -> Aggregate
                        -> Table "ORDERS" as "X ORDERS" Access By ID
                            -> Index "RDB$FOREIGN3" Full Scan
            """),
        ("4.0.7", "recursive",
            """
            Select Expression
                -> Recursion
                    -> Filter
                        -> Table "NODE" as "R NODE" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN6" Range Scan (full match)
                    -> Filter
                        -> Table "NODE" as "R N" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN6" Range Scan (full match)
            """),
        ("4.0.7", "view",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "ORDERS" as "V_ORDERS O" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Unique Scan
                    -> Filter
                        -> Table "CUSTOMERS" as "V_ORDERS C" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Unique Scan
            """),
        ("4.0.7", "selectable procedure",
            """
            Select Expression
                -> Procedure "P_ORDERS" Scan
            """),
        ("4.0.7", "window",
            """
            Select Expression
                -> Window
                    -> Record Buffer (record length: 58)
                        -> Sort (record length: 68, key length: 20)
                            -> Window
                                -> Record Buffer (record length: 41)
                                    -> Table "ORDERS" Full Scan
            """),
        ("4.0.7", "merge-free distinct",
            """
            Select Expression
                -> Unique Sort (record length: 230, key length: 208)
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("4.0.7", "no table",
            """
            Select Expression
                -> Table "RDB$DATABASE" Full Scan
            """),
        ("4.0.7", "quoted",
            """
            Select Expression
                -> Filter
                    -> Table "Mixed Case" as "M" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY7" Unique Scan
            """),
        ("4.0.7", "full outer",
            """
            Select Expression
                -> Full Outer Join
                    -> Nested Loop Join (outer)
                        -> Table "ORDERS" as "O" Full Scan
                        -> Filter
                            -> Table "CUSTOMERS" as "C" Access By ID
                                -> Bitmap
                                    -> Index "RDB$PRIMARY1" Unique Scan
                    -> Nested Loop Join (anti)
                        -> Table "CUSTOMERS" as "C" Full Scan
                        -> Filter
                            -> Table "ORDERS" as "O" Access By ID
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("4.0.7", "merge-candidate",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "ORDERS" as "A" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Range Scan (upper bound: 1/1)
                    -> Filter
                        -> Table "ORDERS" as "B" Access By ID
                            -> Bitmap
                                -> Index "IX_ORDERS_TOTAL" Range Scan (full match)
            """),
        ("4.0.7", "first sort",
            """
            Select Expression
                -> First N Records
                    -> Refetch
                        -> Sort (record length: 430, key length: 408)
                            -> Table "ORDERS" Full Scan
            """),
        ("4.0.7", "count",
            """
            Select Expression
                -> Aggregate
                    -> Table "ORDERS" Full Scan
            """),
        ("4.0.7", "in subquery",
            """
            Select Expression
                -> Filter
                    -> Filter
                        -> Table "ORDERS" Access By ID
                            -> Bitmap And
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
            Select Expression
                -> Filter
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("4.0.7", "lateral",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Table "CUSTOMERS" as "C" Full Scan
                    -> First N Records
                        -> Refetch
                            -> Sort (record length: 36, key length: 12)
                                -> Filter
                                    -> Table "ORDERS" as "X O" Access By ID
                                        -> Bitmap
                                            -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("4.0.7", "gtt",
            """
            Select Expression
                -> Table "GTT_X" Full Scan
            """),
        ("4.0.7", "virtual",
            """
            Select Expression
                -> Table "MON$ATTACHMENTS" Full Scan
            """),
        ("4.0.7", "cross",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Table "CUSTOMERS" as "A" Full Scan
                    -> Filter
                        -> Table "CUSTOMERS" as "B" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Range Scan (lower bound: 1/1)
            """),
        ("4.0.7", "starting",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("5.0.4", "full scan",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Full Scan
            """),
        ("5.0.4", "unique index",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY2" Unique Scan
            """),
        ("5.0.4", "index range bitmap",
            """
            Select Expression
                -> Filter
                    -> Table "T_BIG" Access By ID
                        -> Bitmap
                            -> Index "IX_BIG_K" Range Scan (lower bound: 1/1, upper bound: 1/1)
            """),
        ("5.0.4", "two bitmaps and/or",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap And
                            -> Bitmap Or
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (upper bound: 1/1)
                            -> Bitmap
                                -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("5.0.4", "sort",
            """
            Select Expression
                -> Sort (record length: 454, key length: 208)
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("5.0.4", "order by index",
            """
            Select Expression
                -> Table "T_BIG" Access By ID
                    -> Index "IX_BIG_K" Full Scan
            """),
        ("5.0.4", "hash join",
            """
            Select Expression
                -> Filter
                    -> Hash Join (inner)
                        -> Table "ORDERS" as "O" Full Scan
                        -> Record Buffer (record length: 441)
                            -> Table "CUSTOMERS" as "C" Full Scan
            """),
        ("5.0.4", "nested loop",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "CUSTOMERS" as "C" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Unique Scan
                    -> Filter
                        -> Table "ORDERS" as "O" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("5.0.4", "outer join",
            """
            Select Expression
                -> Nested Loop Join (outer)
                    -> Table "CUSTOMERS" as "C" Full Scan
                    -> Filter
                        -> Table "ORDERS" as "O" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("5.0.4", "aggregate",
            """
            Select Expression
                -> Aggregate
                    -> Table "ORDERS" Access By ID
                        -> Index "IX_ORDERS_STATUS" Full Scan
            """),
        ("5.0.4", "first skip",
            """
            Select Expression
                -> First N Records
                    -> Skip N Records
                        -> Table "ORDERS" Access By ID
                            -> Index "RDB$PRIMARY2" Full Scan
            """),
        ("5.0.4", "offset fetch",
            """
            Select Expression
                -> First N Records
                    -> Skip N Records
                        -> Refetch
                            -> Sort (record length: 430, key length: 408)
                                -> Table "ORDERS" Full Scan
            """),
        ("5.0.4", "union",
            """
            Select Expression
                -> Unique Sort (record length: 44, key length: 8)
                    -> Union
                        -> Table "CUSTOMERS" Full Scan
                        -> Filter
                            -> Table "ORDERS" Access By ID
                                -> Bitmap
                                    -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
        ("5.0.4", "subquery",
            """
            Sub-query
                -> Filter
                    -> Table "ORDERS" as "O" Access By ID
                        -> Bitmap And
                            -> Bitmap
                                -> Index "RDB$FOREIGN3" Range Scan (full match)
                            -> Bitmap
                                -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
            Sub-query
                -> Singularity Check
                    -> Aggregate
                        -> Filter
                            -> Table "ORDERS" as "O" Access By ID
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
            Select Expression
                -> Filter
                    -> Table "CUSTOMERS" as "C" Full Scan
            """),
        ("5.0.4", "in list",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY2" List Scan (full match)
            """),
        ("5.0.4", "derived table",
            """
            Select Expression
                -> Filter
                    -> Aggregate
                        -> Table "ORDERS" as "X ORDERS" Access By ID
                            -> Index "RDB$FOREIGN3" Full Scan
            """),
        ("5.0.4", "recursive",
            """
            Select Expression
                -> Recursion
                    -> Filter
                        -> Table "NODE" as "R NODE" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN6" Range Scan (full match)
                    -> Filter
                        -> Table "NODE" as "R N" Access By ID
                            -> Bitmap
                                -> Index "RDB$FOREIGN6" Range Scan (full match)
            """),
        ("5.0.4", "view",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "ORDERS" as "V_ORDERS O" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Unique Scan
                    -> Filter
                        -> Table "CUSTOMERS" as "V_ORDERS C" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Unique Scan
            """),
        ("5.0.4", "selectable procedure",
            """
            Select Expression
                -> Procedure "P_ORDERS" Scan
            """),
        ("5.0.4", "window",
            """
            Select Expression
                -> Window
                    -> Window Partition
                        -> Record Buffer (record length: 58)
                            -> Sort (record length: 68, key length: 20)
                                -> Window Partition
                                    -> Window Buffer
                                        -> Record Buffer (record length: 41)
                                            -> Table "ORDERS" Full Scan
            """),
        ("5.0.4", "merge-free distinct",
            """
            Select Expression
                -> Unique Sort (record length: 230, key length: 208)
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("5.0.4", "no table",
            """
            Select Expression
                -> Table "RDB$DATABASE" Full Scan
            """),
        ("5.0.4", "quoted",
            """
            Select Expression
                -> Filter
                    -> Table "Mixed Case" as "M" Access By ID
                        -> Bitmap
                            -> Index "RDB$PRIMARY7" Unique Scan
            """),
        ("5.0.4", "full outer",
            """
            Select Expression
                -> Full Outer Join
                    -> Nested Loop Join (outer)
                        -> Table "ORDERS" as "O" Full Scan
                        -> Filter
                            -> Table "CUSTOMERS" as "C" Access By ID
                                -> Bitmap
                                    -> Index "RDB$PRIMARY1" Unique Scan
                    -> Nested Loop Join (outer)
                        -> Table "CUSTOMERS" as "C" Full Scan
                        -> Filter
                            -> Table "ORDERS" as "O" Access By ID
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("5.0.4", "merge-candidate",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Filter
                        -> Table "ORDERS" as "A" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY2" Range Scan (upper bound: 1/1)
                    -> Filter
                        -> Table "ORDERS" as "B" Access By ID
                            -> Bitmap
                                -> Index "IX_ORDERS_TOTAL" Range Scan (full match)
            """),
        ("5.0.4", "first sort",
            """
            Select Expression
                -> First N Records
                    -> Refetch
                        -> Sort (record length: 430, key length: 408)
                            -> Table "ORDERS" Full Scan
            """),
        ("5.0.4", "count",
            """
            Select Expression
                -> Aggregate
                    -> Table "ORDERS" Full Scan
            """),
        ("5.0.4", "in subquery",
            """
            Sub-query
                -> Filter
                    -> Filter
                        -> Table "ORDERS" Access By ID
                            -> Bitmap And
                                -> Bitmap
                                    -> Index "RDB$FOREIGN3" Range Scan (full match)
                                -> Bitmap
                                    -> Index "IX_ORDERS_TOTAL" Range Scan (lower bound: 1/1)
            Select Expression
                -> Filter
                    -> Table "CUSTOMERS" Full Scan
            """),
        ("5.0.4", "lateral",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Table "CUSTOMERS" as "C" Full Scan
                    -> First N Records
                        -> Refetch
                            -> Sort (record length: 36, key length: 12)
                                -> Filter
                                    -> Table "ORDERS" as "X O" Access By ID
                                        -> Bitmap
                                            -> Index "RDB$FOREIGN3" Range Scan (full match)
            """),
        ("5.0.4", "gtt",
            """
            Select Expression
                -> Table "GTT_X" Full Scan
            """),
        ("5.0.4", "virtual",
            """
            Select Expression
                -> Table "MON$ATTACHMENTS" Full Scan
            """),
        ("5.0.4", "cross",
            """
            Select Expression
                -> Nested Loop Join (inner)
                    -> Table "CUSTOMERS" as "A" Full Scan
                    -> Filter
                        -> Table "CUSTOMERS" as "B" Access By ID
                            -> Bitmap
                                -> Index "RDB$PRIMARY1" Range Scan (lower bound: 1/1)
            """),
        ("5.0.4", "starting",
            """
            Select Expression
                -> Filter
                    -> Table "ORDERS" Access By ID
                        -> Bitmap
                            -> Index "IX_ORDERS_STATUS" Range Scan (full match)
            """),
    ];
}
