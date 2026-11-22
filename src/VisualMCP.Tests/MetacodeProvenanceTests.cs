using Microsoft.Data.Sqlite;
using Snitch.Metacode.Indexing;
using Snitch.Storage;
using Snitch.Storage.Schema;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// Where stored metacode CAME FROM. Every row of the AST (mc_document/mc_tree/mc_node) carries the file
/// the content came from, plus the <c>decompiled</c> flag — which stays false for every row this server
/// writes, because a binary is decompiled by REA, not here. The solution's own text files that no
/// frontend reads are in the AST too, as <c>file</c> nodes.
/// </summary>
public sealed class MetacodeProvenanceTests
{
    private const string Counter = """
        namespace Demo;

        public static class Counter
        {
            public static int Sum(int n)
            {
                var total = 0;
                for (var i = 0; i < n; i++)
                {
                    total += i;
                }

                return total;
            }
        }
        """;

    private static (FakeWorkspace Workspace, VisualMcpStore Store, MetacodeIndexService Index) Create()
    {
        var workspace = FakeWorkspace.Create(("Counter.cs", Counter));
        var store = new VisualMcpStore(workspace);
        return (workspace, store, new MetacodeIndexService(workspace, store));
    }

    // ── the solution's files, all of them ──────────────────────────────────────────────

    [Fact]
    public async Task A_file_no_frontend_reads_is_in_the_AST_as_a_file_node()
    {
        var (workspace, store, index) = Create();
        using (workspace)
        using (store)
        using (index)
        {
            var notes = workspace.PathOf("notes.md");
            File.WriteAllText(notes, "# Notes\n\nfirst\nsecond\n");

            var report = await index.BuildAsync();
            Assert.Null(report.Error);
            Assert.True(report.Unsupported >= 1, "notes.md should be stored natively only");

            // The tree row says what the file is, and where it came from.
            var row = Assert.Single(index.Trees(path: notes));
            Assert.Equal("file", row.Kind);
            Assert.Equal("notes.md", row.Name);
            Assert.Equal(notes, row.SourcePath);
            Assert.False(row.Decompiled);

            // The AST has it too: one File node carrying the file's own description.
            var tree = Assert.Single(index.Ast(path: notes).Declarations);
            Assert.Equal("file", tree.Kind);
            Assert.Equal(notes, tree.SourcePath);
            Assert.False(tree.Decompiled);

            var node = Assert.Single(tree.Root);
            Assert.Equal("File", node.Kind);
            Assert.Equal("notes.md", node.Data.GetProperty("name").GetString());
            Assert.Equal("md", node.Data.GetProperty("language").GetString());
            Assert.Equal(notes, node.Data.GetProperty("path").GetString());

            // The text itself is the other half of the record, tagged with the language it was read as.
            Assert.Equal(("md", "# Notes\n\nfirst\nsecond\n"), index.Source(notes)!.Value);

            var status = index.Status();

            // Three files have no frontend in this workspace: notes.md and the two project files the
            // fake solution carries, each of them one `file` node.
            Assert.Equal(3, status.Files);
            Assert.Equal(0, status.Decompiled);
        }
    }

    [Fact]
    public async Task Code_read_from_source_records_its_file_and_is_not_flagged_decompiled()
    {
        var (workspace, store, index) = Create();
        using (workspace)
        using (store)
        using (index)
        {
            await index.BuildAsync();
            var path = workspace.PathOf("Counter.cs");

            Assert.All(index.Trees(path: path),
                row =>
                {
                    Assert.Equal(path, row.SourcePath);
                    Assert.False(row.Decompiled);
                });

            var tree = Assert.Single(index.Ast(symbol: "Sum").Declarations);
            Assert.Equal(path, tree.SourcePath);
            Assert.False(tree.Decompiled);

            // The columns are really there, not only in the projection: the raw AST table has them.
            Assert.True(
                CountInStore(store, "SELECT COUNT(*) FROM mc_node WHERE decompiled = 0 AND source_path = $path;", path) > 0);
        }
    }

    // ── the schema grows in place ──────────────────────────────────────────────────────

    [Fact]
    public void An_older_store_gains_the_provenance_columns_without_losing_its_rows()
    {
        var database = Path.Combine(Path.GetTempPath(), "vmcp-schema-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using var connection = new SqliteConnection($"Data Source={database}");
            connection.Open();

            // The shape a store written before the provenance columns has.
            using (var create = connection.CreateCommand())
            {
                create.CommandText = """
                    CREATE TABLE "mc_document" (
                        "path" TEXT NOT NULL CONSTRAINT "PK_mc_document" PRIMARY KEY,
                        "project" TEXT NOT NULL,
                        "hash" TEXT NOT NULL,
                        "mtime" INTEGER NOT NULL,
                        "language" TEXT NOT NULL,
                        "declarations" INTEGER NOT NULL,
                        "nodes" INTEGER NOT NULL,
                        "diagnostics" INTEGER NOT NULL,
                        "indexed_at" TEXT NOT NULL
                    );
                    INSERT INTO "mc_document"
                        ("path", "project", "hash", "mtime", "language", "declarations", "nodes", "diagnostics", "indexed_at")
                    VALUES ('D:\old\Counter.cs', 'Probe', 'H', 0, 'cs', 3, 9, 0, '2026-01-01T00:00:00+00:00');
                    """;
                create.ExecuteNonQuery();
            }

            VisualMcpSchema.EnsureMetacode(connection);

            using var read = connection.CreateCommand();
            read.CommandText = "SELECT source_path, decompiled FROM mc_document WHERE path = 'D:\\old\\Counter.cs';";
            using var reader = read.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(string.Empty, reader.GetString(0));
            Assert.Equal(0, reader.GetInt32(1));
        }
        finally
        {
            try { File.Delete(database); } catch (IOException) { /* best effort */ }
        }
    }

    private static int CountInStore(VisualMcpStore store, string sql, string path)
    {
        using var connection = new SqliteConnection($"Data Source={store.EnsureMetacodeDatabase()}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$path", path);
        return Convert.ToInt32(command.ExecuteScalar());
    }
}
