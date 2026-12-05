using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LogMyDay.Api.Infrastructure.Data.Migrations.UserData
{
    /// <inheritdoc />
    public partial class AddReminderFieldDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LogMyDay_ReminderFieldDefaults",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReminderId = table.Column<int>(type: "INTEGER", nullable: false),
                    FieldTagId = table.Column<int>(type: "INTEGER", nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LogMyDay_ReminderFieldDefaults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LogMyDay_ReminderFieldDefaults_LogMyDay_Reminders_ReminderId",
                        column: x => x.ReminderId,
                        principalTable: "LogMyDay_Reminders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LogMyDay_ReminderFieldDefaults_LogMyDay_Tags_FieldTagId",
                        column: x => x.FieldTagId,
                        principalTable: "LogMyDay_Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LogMyDay_ReminderFieldDefaults_FieldTagId",
                table: "LogMyDay_ReminderFieldDefaults",
                column: "FieldTagId");

            migrationBuilder.CreateIndex(
                name: "IX_LogMyDay_ReminderFieldDefaults_ReminderId_FieldTagId",
                table: "LogMyDay_ReminderFieldDefaults",
                columns: new[] { "ReminderId", "FieldTagId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LogMyDay_ReminderFieldDefaults");
        }
    }
}
