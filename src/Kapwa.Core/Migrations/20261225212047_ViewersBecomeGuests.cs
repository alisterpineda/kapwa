using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kapwa.Core.Migrations
{
    /// <inheritdoc />
    public partial class ViewersBecomeGuests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder) =>
            // Whoever was a viewer read with the restrictions that are now the guest's, so an upgrade reveals nothing to them.
            migrationBuilder.Sql("""UPDATE "Users" SET "Role" = 'Guest' WHERE "Role" = 'Viewer';""");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            // The older version restricts a viewer, so a full viewer stays one.
            migrationBuilder.Sql("""UPDATE "Users" SET "Role" = 'Viewer' WHERE "Role" = 'Guest';""");
    }
}
