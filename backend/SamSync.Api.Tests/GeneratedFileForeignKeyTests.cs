using Microsoft.EntityFrameworkCore;
using SamSyncOrbit.SharedData;
using SamSyncOrbit.SharedData.Entities;
using Xunit;

namespace SamSync.Api.Tests;

/// <summary>
/// EF only inserts the generated file before the snapshot (one SaveChanges) when it knows the foreign key.
/// Without it, live PDF generation failed with 23503 on document_snapshots_generated_file_id_fkey.
/// </summary>
public class GeneratedFileForeignKeyTests
{
    [Theory]
    [InlineData(typeof(DocumentSnapshot))]
    [InlineData(typeof(SamDocumentEntity))]
    public void Generated_file_id_is_a_known_foreign_key(System.Type entity)
    {
        using var db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql("Host=unused").UseSnakeCaseNamingConvention().Options);
        var fk = db.Model.FindEntityType(entity)!.GetForeignKeys()
            .SingleOrDefault(f => f.Properties.Single().Name == "GeneratedFileId");
        Assert.NotNull(fk);
        Assert.Equal(typeof(PlatformGeneratedFile), fk!.PrincipalEntityType.ClrType);
    }
}
