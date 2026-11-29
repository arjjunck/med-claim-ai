using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediClaim.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddChatTraceAndFeedback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "BestDistance",
                table: "ChatHistory",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<List<Guid>>(
                name: "CitedChunkIds",
                table: "ChatHistory",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'::uuid[]"); // existing rows get an empty array

            migrationBuilder.AddColumn<string>(
                name: "EmbeddingModel",
                table: "ChatHistory",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FeedbackAt",
                table: "ChatHistory",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FeedbackComment",
                table: "ChatHistory",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InputTokens",
                table: "ChatHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LatencyMs",
                table: "ChatHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Model",
                table: "ChatHistory",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OutputTokens",
                table: "ChatHistory",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "Rating",
                table: "ChatHistory",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<List<Guid>>(
                name: "RetrievedChunkIds",
                table: "ChatHistory",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'::uuid[]"); // existing rows get an empty array

            migrationBuilder.AddColumn<string>(
                name: "TraceId",
                table: "ChatHistory",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChatHistory_Rating",
                table: "ChatHistory",
                column: "Rating");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ChatHistory_Rating",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "BestDistance",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "CitedChunkIds",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "EmbeddingModel",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "FeedbackAt",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "FeedbackComment",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "InputTokens",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "LatencyMs",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "Model",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "OutputTokens",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "Rating",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "RetrievedChunkIds",
                table: "ChatHistory");

            migrationBuilder.DropColumn(
                name: "TraceId",
                table: "ChatHistory");
        }
    }
}
