using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "categories",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_categories", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_categories_slug", "slug = lower(btrim(slug))");
                    table.ForeignKey(
                        name: "FK_categories_categories_tenant_id_parent_id",
                        columns: x => new { x.tenant_id, x.parent_id },
                        principalTable: "categories",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_categories_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "import_jobs",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    rows = table.Column<int>(type: "integer", nullable: false),
                    errors = table.Column<string>(type: "jsonb", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_import_jobs", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_import_jobs_status", "status IN ('dry_run', 'applied', 'failed')");
                    table.ForeignKey(
                        name: "FK_import_jobs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_import_jobs_users_tenant_id_created_by",
                        columns: x => new { x.tenant_id, x.created_by },
                        principalTable: "users",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "products",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name_ar = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    name_en = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    description_ar = table.Column<string>(type: "text", nullable: true),
                    description_en = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_products", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_products_slug", "slug = lower(btrim(slug))");
                    table.CheckConstraint("CK_products_status", "status IN ('draft', 'active', 'archived')");
                    table.CheckConstraint("CK_products_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_products_categories_tenant_id_category_id",
                        columns: x => new { x.tenant_id, x.category_id },
                        principalTable: "categories",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_products_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "product_images",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    object_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    bytes = table.Column<long>(type: "bigint", nullable: false),
                    width = table.Column<int>(type: "integer", nullable: false),
                    height = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_images", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_product_images_bytes", "bytes > 0");
                    table.ForeignKey(
                        name: "FK_product_images_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "product_options",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_options", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_product_options_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "variants",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sku = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    barcode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    price = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    compare_at_price = table.Column<decimal>(type: "numeric(12,2)", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variants", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("CK_variants_compare_at_price", "compare_at_price is null or compare_at_price >= 0");
                    table.CheckConstraint("CK_variants_price", "price >= 0");
                    table.CheckConstraint("CK_variants_sku", "sku = btrim(sku) and sku <> ''");
                    table.ForeignKey(
                        name: "FK_variants_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "product_option_values",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    option_id = table.Column<Guid>(type: "uuid", nullable: false),
                    value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_option_values", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "FK_product_option_values_product_options_tenant_id_option_id",
                        columns: x => new { x.tenant_id, x.option_id },
                        principalTable: "product_options",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "variant_costs",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cost = table.Column<decimal>(type: "numeric(12,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variant_costs", x => new { x.tenant_id, x.variant_id });
                    table.CheckConstraint("CK_variant_costs_cost", "cost >= 0");
                    table.ForeignKey(
                        name: "FK_variant_costs_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "variant_option_values",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    option_value_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variant_option_values", x => new { x.tenant_id, x.variant_id, x.option_value_id });
                    table.ForeignKey(
                        name: "FK_variant_option_values_product_option_values_tenant_id_optio~",
                        columns: x => new { x.tenant_id, x.option_value_id },
                        principalTable: "product_option_values",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_variant_option_values_variants_tenant_id_variant_id",
                        columns: x => new { x.tenant_id, x.variant_id },
                        principalTable: "variants",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_categories_tenant_id_parent_id",
                table: "categories",
                columns: new[] { "tenant_id", "parent_id", "sort" });

            migrationBuilder.CreateIndex(
                name: "ux_categories_tenant_id_slug",
                table: "categories",
                columns: new[] { "tenant_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_import_jobs_tenant_id_created_by",
                table: "import_jobs",
                columns: new[] { "tenant_id", "created_by" });

            migrationBuilder.CreateIndex(
                name: "ix_product_images_tenant_id_product_id",
                table: "product_images",
                columns: new[] { "tenant_id", "product_id", "sort" });

            migrationBuilder.CreateIndex(
                name: "ux_product_images_tenant_id_object_key",
                table: "product_images",
                columns: new[] { "tenant_id", "object_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_product_option_values_tenant_id_option_id_value",
                table: "product_option_values",
                columns: new[] { "tenant_id", "option_id", "value" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_product_options_tenant_id_product_id_name",
                table: "product_options",
                columns: new[] { "tenant_id", "product_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_id_category_id",
                table: "products",
                columns: new[] { "tenant_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_id_status",
                table: "products",
                columns: new[] { "tenant_id", "status", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "ux_products_tenant_id_slug",
                table: "products",
                columns: new[] { "tenant_id", "slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_variant_option_values_tenant_id_option_value_id",
                table: "variant_option_values",
                columns: new[] { "tenant_id", "option_value_id" });

            migrationBuilder.CreateIndex(
                name: "ix_variants_tenant_id_product_id",
                table: "variants",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ux_variants_tenant_id_barcode",
                table: "variants",
                columns: new[] { "tenant_id", "barcode" },
                unique: true,
                filter: "barcode is not null");

            migrationBuilder.CreateIndex(
                name: "ux_variants_tenant_id_sku",
                table: "variants",
                columns: new[] { "tenant_id", "sku" },
                unique: true);
            // Row level security, one FOR ALL policy per table, and the application's
            // grants. bdaey_app reads and writes catalog rows inside its tenant and
            // nothing else. DELETE is granted only where a row is genuinely disposable:
            // an option, a link, an image. A product is archived, a variant and a cost
            // are changed, and an import job is the record of what happened.
            migrationBuilder.Sql(
                """
                ALTER TABLE categories ENABLE ROW LEVEL SECURITY;
                ALTER TABLE categories FORCE ROW LEVEL SECURITY;

                ALTER TABLE products ENABLE ROW LEVEL SECURITY;
                ALTER TABLE products FORCE ROW LEVEL SECURITY;

                ALTER TABLE product_options ENABLE ROW LEVEL SECURITY;
                ALTER TABLE product_options FORCE ROW LEVEL SECURITY;

                ALTER TABLE product_option_values ENABLE ROW LEVEL SECURITY;
                ALTER TABLE product_option_values FORCE ROW LEVEL SECURITY;

                ALTER TABLE variants ENABLE ROW LEVEL SECURITY;
                ALTER TABLE variants FORCE ROW LEVEL SECURITY;

                ALTER TABLE variant_option_values ENABLE ROW LEVEL SECURITY;
                ALTER TABLE variant_option_values FORCE ROW LEVEL SECURITY;

                ALTER TABLE variant_costs ENABLE ROW LEVEL SECURITY;
                ALTER TABLE variant_costs FORCE ROW LEVEL SECURITY;

                ALTER TABLE product_images ENABLE ROW LEVEL SECURITY;
                ALTER TABLE product_images FORCE ROW LEVEL SECURITY;

                ALTER TABLE import_jobs ENABLE ROW LEVEL SECURITY;
                ALTER TABLE import_jobs FORCE ROW LEVEL SECURITY;

                CREATE POLICY categories_isolation ON categories
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY products_isolation ON products
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY product_options_isolation ON product_options
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY product_option_values_isolation ON product_option_values
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY variants_isolation ON variants
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY variant_option_values_isolation ON variant_option_values
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY variant_costs_isolation ON variant_costs
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY product_images_isolation ON product_images
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                CREATE POLICY import_jobs_isolation ON import_jobs
                  USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
                  WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

                GRANT SELECT, INSERT, UPDATE ON categories TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON products TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON product_options TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON product_option_values TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON variants TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON variant_option_values TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON variant_costs TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON product_images TO bdaey_app;
                GRANT SELECT, INSERT, UPDATE ON import_jobs TO bdaey_app;

                GRANT DELETE ON product_options TO bdaey_app;
                GRANT DELETE ON product_option_values TO bdaey_app;
                GRANT DELETE ON variant_option_values TO bdaey_app;
                GRANT DELETE ON product_images TO bdaey_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "import_jobs");

            migrationBuilder.DropTable(
                name: "product_images");

            migrationBuilder.DropTable(
                name: "variant_costs");

            migrationBuilder.DropTable(
                name: "variant_option_values");

            migrationBuilder.DropTable(
                name: "product_option_values");

            migrationBuilder.DropTable(
                name: "variants");

            migrationBuilder.DropTable(
                name: "product_options");

            migrationBuilder.DropTable(
                name: "products");

            migrationBuilder.DropTable(
                name: "categories");
        }
    }
}
