using System.Text;
using Microsoft.Data.Sqlite;

namespace YuGiOh_Unrestricted.Security;

internal static class RecoveryCommand
{
    public static string? ConnectionString(string[] args)
    {
        if (args.Length != 3 || !Guid.TryParse(args[1], out var userId) || userId == Guid.Empty ||
            !Path.IsPathFullyQualified(args[2]) || !File.Exists(args[2]) || Console.IsInputRedirected)
            return null;

        return new SqliteConnectionStringBuilder { DataSource = args[2], Mode = SqliteOpenMode.ReadWrite }.ToString();
    }

    public static async Task<int> RunAsync(AccountService accounts, Guid userId)
    {
        Console.Write("New password: ");
        var first = ReadSecret();
        Console.Write("Confirm new password: ");
        var confirmation = ReadSecret();
        var updated = first is not null && string.Equals(first, confirmation, StringComparison.Ordinal) &&
            await accounts.ResetPasswordAsync(userId, first, CancellationToken.None);
        Console.WriteLine(updated ? "Credentials updated. Prior sessions were invalidated." : "Credentials were not changed.");
        return updated ? 0 : 1;
    }

    private static string? ReadSecret()
    {
        var input = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key is ConsoleKey.Enter or ConsoleKey.Escape)
            {
                Console.WriteLine();
                return key.Key == ConsoleKey.Enter ? input.ToString() : null;
            }
            if (key.Key == ConsoleKey.Backspace && input.Length > 0)
                input.Length--;
            else if (!char.IsControl(key.KeyChar))
                input.Append(key.KeyChar);

            if (input.Length > 256)
            {
                Console.WriteLine();
                return null;
            }
        }
    }
}
