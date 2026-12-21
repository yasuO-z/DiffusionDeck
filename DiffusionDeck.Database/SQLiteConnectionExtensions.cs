using System.Linq.Expressions;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SQLite;

public static class SQLiteConnectionExtensions
{
    public static bool HasColumn(this SQLiteConnection db, string tableName, string columnName)
    {
        var result =
            db.ExecuteScalar<int>(
                "SELECT COUNT(1) FROM sqlite_master AS m JOIN pragma_table_info(m.name) AS p WHERE m.type = 'table' and m.name = ? and p.name = ?", tableName, columnName);

        return result > 0;
    }

    public static int CreateCompositeIndex<T>(this SQLiteConnection db, Expression<Func<T, object>> property, bool unique = false)
    {
        if (property.Body is not NewExpression newExpression)
        {
            throw new ArgumentException("The lambda expression must be a new expression specifying multiple properties.", nameof(property));
        }

        var map = db.GetMapping<T>();
        var colNames = new List<string>();
        foreach (var arg in newExpression.Arguments)
        {
            var expr = arg is UnaryExpression unary && unary.NodeType == ExpressionType.Convert ? unary.Operand : arg;
            if (expr is MemberExpression memberExpression)
            {
                var colName = map.FindColumnWithPropertyName(memberExpression.Member.Name).Name;
                colNames.Add(colName);
            }
        }

        if (colNames.Count == 0)
        {
            throw new ArgumentException("No valid column properties found in composite index expression.", nameof(property));
        }

        return db.CreateIndex(map.TableName, [.. colNames], unique);
    }

    public static bool TableExist(this SQLiteConnection db, string name)
    {
        const string sql = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=?;";
        var cmd = db.CreateCommand(sql, name);
        var result = cmd.ExecuteScalar<int>();

        return result > 0;
    }

    //public static void AddRegex(this SQLiteConnection connection)
    //{
    //    connection.CreateFunction(
    //        "regexp",
    //        (string pattern, string input)
    //            => Regex.IsMatch(input, pattern));
    //}

}
