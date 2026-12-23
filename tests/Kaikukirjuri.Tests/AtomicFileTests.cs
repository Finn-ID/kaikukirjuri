namespace Kaikukirjuri.Tests;

public class AtomicFileTests
{
    [Fact]
    public void A_failed_write_keeps_the_earlier_file_and_leaves_no_temporary_file()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(folder, "settings.json");
        AtomicFile.Write(path, "old");

        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => AtomicFile.Write(path, "new"));

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(folder));
    }

    [Fact]
    public void A_file_name_of_the_greatest_length_can_be_written()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, new string('a', 251) + ".txt");

        AtomicFile.Write(path, "text");

        Assert.Equal("text", File.ReadAllText(path));
    }

    [Fact]
    public void The_replaced_file_is_kept_when_a_backup_path_is_given()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(folder, "a.txt");
        var backup = Path.Combine(folder, "a (vanha).txt");
        AtomicFile.Write(path, "vanha", backupPath: backup);
        Assert.False(File.Exists(backup));

        AtomicFile.Write(path, "uusi", backupPath: backup);

        Assert.Equal(("uusi", "vanha"), (File.ReadAllText(path), File.ReadAllText(backup)));
    }
}
