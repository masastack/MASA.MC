using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Masa.Mc.EntityFrameworkCore.SqlServer.Migrations
{
    public partial class RemoveSelectReceiverType : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SelectReceiverType",
                table: "MessageTasks");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SelectReceiverType",
                table: "MessageTasks",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }
    }
}
