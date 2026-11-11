using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DoctorRx.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SafetyCleanupMrcpInstruction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                UPDATE InvestigationCatalogItems
                SET DefaultInstructions = NULL
                WHERE DefaultInstructions = '6 hours fasting required';
            ");

            migrationBuilder.Sql(@"
                UPDATE Medicines
                SET Description = NULL
                WHERE Description = '6 hours fasting required';
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

