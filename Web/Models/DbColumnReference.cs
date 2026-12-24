using System;
using System.Collections.Generic;
using System.Linq;


namespace QueryTree.Models
{

    /// <summary>
    /// A column's name, for looking it up in any case. A record struct because it is a dictionary
    /// key: a plain struct's default hash may use only its first field, so all the columns of a
    /// schema collided and building the lookup for 9,000 of them took seconds.
    /// </summary>
    public readonly record struct DbColumnReference
    {
        public DbColumnReference(string schema, string name, string column)
        {
            Schema = schema == null ? null : schema.ToLower();
            Name = name.ToLower();
            Column = column.ToLower();
        }

        public string Schema { get; }
        public string Name { get; }
        public string Column { get; }
    }
}