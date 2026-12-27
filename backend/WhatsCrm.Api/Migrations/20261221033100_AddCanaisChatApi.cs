using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace WhatsCrm.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCanaisChatApi : Migration
    {
        /// <summary>
        /// Canais (SPEC-015). Nenhum dado existente é perdido: cada conta de WhatsApp vira um canal,
        /// as conversas passam a apontar para o canal da conta em que estavam e os usuários recebem
        /// um número por empresa, na ordem em que foram criados.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1) Canais.
            migrationBuilder.CreateTable(
                name: "canais",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    empresa_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nome = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    chave = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canais", x => x.id);
                    table.ForeignKey(
                        name: "FK_canais_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_canais_chave",
                table: "canais",
                column: "chave",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_canais_empresa_id_tipo",
                table: "canais",
                columns: new[] { "empresa_id", "tipo" });

            // 2) Cada conta de WhatsApp existente ganha o seu canal, com o mesmo estado (ativa ou não).
            //    A coluna nasce opcional, é preenchida e só então passa a ser obrigatória.
            migrationBuilder.AddColumn<Guid>(
                name: "canal_id",
                table: "whatsapp_contas",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("UPDATE whatsapp_contas SET canal_id = gen_random_uuid();");

            migrationBuilder.Sql(@"
                INSERT INTO canais (id, empresa_id, tipo, nome, chave, ativo, created_at, updated_at)
                SELECT w.canal_id,
                       w.empresa_id,
                       'WHATSAPP',
                       w.numero_exibicao,
                       substr(replace(gen_random_uuid()::text, '-', ''), 1, 12),
                       w.ativo,
                       w.created_at,
                       w.updated_at
                FROM whatsapp_contas w;");

            migrationBuilder.AlterColumn<Guid>(
                name: "canal_id",
                table: "whatsapp_contas",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_whatsapp_contas_canal_id",
                table: "whatsapp_contas",
                column: "canal_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_whatsapp_contas_canais_canal_id",
                table: "whatsapp_contas",
                column: "canal_id",
                principalTable: "canais",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // 3) As conversas trocam a conta de WhatsApp pelo canal dessa conta.
            migrationBuilder.AddColumn<Guid>(
                name: "canal_id",
                table: "conversas",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(@"
                UPDATE conversas c
                SET canal_id = w.canal_id
                FROM whatsapp_contas w
                WHERE w.id = c.whatsapp_conta_id;");

            migrationBuilder.AlterColumn<Guid>(
                name: "canal_id",
                table: "conversas",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_conversas_whatsapp_contas_whatsapp_conta_id",
                table: "conversas");

            migrationBuilder.DropIndex(
                name: "IX_conversas_whatsapp_conta_id",
                table: "conversas");

            migrationBuilder.DropIndex(
                name: "IX_conversas_contato_id_whatsapp_conta_id",
                table: "conversas");

            migrationBuilder.DropColumn(
                name: "whatsapp_conta_id",
                table: "conversas");

            migrationBuilder.CreateIndex(
                name: "IX_conversas_canal_id",
                table: "conversas",
                column: "canal_id");

            migrationBuilder.CreateIndex(
                name: "IX_conversas_contato_id_canal_id",
                table: "conversas",
                columns: new[] { "contato_id", "canal_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_conversas_canais_canal_id",
                table: "conversas",
                column: "canal_id",
                principalTable: "canais",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddColumn<string>(
                name: "provider_chat_id",
                table: "conversas",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            // 4) Número público do usuário dentro da empresa, na ordem de criação.
            //    O índice único só é criado depois de todos estarem numerados.
            migrationBuilder.AddColumn<long>(
                name: "numero",
                table: "usuarios",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.Sql(@"
                UPDATE usuarios u
                SET numero = n.numero
                FROM (
                    SELECT id, row_number() OVER (PARTITION BY empresa_id ORDER BY created_at, id) AS numero
                    FROM usuarios
                ) n
                WHERE n.id = u.id;");

            // Sem valor padrão: quem criar um usuário é obrigado a informar o número.
            migrationBuilder.Sql("ALTER TABLE usuarios ALTER COLUMN numero DROP DEFAULT;");

            migrationBuilder.DropIndex(
                name: "IX_usuarios_empresa_id",
                table: "usuarios");

            migrationBuilder.CreateIndex(
                name: "IX_usuarios_empresa_id_numero",
                table: "usuarios",
                columns: new[] { "empresa_id", "numero" },
                unique: true);

            migrationBuilder.CreateTable(
                name: "empresa_sequencias",
                columns: table => new
                {
                    empresa_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ultimo_valor = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_empresa_sequencias", x => new { x.empresa_id, x.nome });
                    table.ForeignKey(
                        name: "FK_empresa_sequencias_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql(@"
                INSERT INTO empresa_sequencias (empresa_id, nome, ultimo_valor)
                SELECT empresa_id, 'USUARIO', max(numero)
                FROM usuarios
                GROUP BY empresa_id;");

            // 5) Mensagens: quem enviou, link de arquivo recebido e id do provedor mais longo.
            migrationBuilder.AlterColumn<string>(
                name: "provider_message_id",
                table: "mensagens",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "enviada_por_usuario_id",
                table: "mensagens",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "midia_mime",
                table: "mensagens",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "midia_nome",
                table: "mensagens",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "midia_tamanho",
                table: "mensagens",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "midia_url",
                table: "mensagens",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_mensagens_enviada_por_usuario_id",
                table: "mensagens",
                column: "enviada_por_usuario_id");

            migrationBuilder.AddForeignKey(
                name: "FK_mensagens_usuarios_enviada_por_usuario_id",
                table: "mensagens",
                column: "enviada_por_usuario_id",
                principalTable: "usuarios",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // 6) Contato pode existir sem telefone (quem chega por canal de API nem sempre informa).
            migrationBuilder.AlterColumn<string>(
                name: "telefone",
                table: "contatos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            // 7) Canal de API, identidades dos contatos nos canais e a fila de entregas.
            migrationBuilder.CreateTable(
                name: "canais_chat_api",
                columns: table => new
                {
                    canal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    token_protegido = table.Column<string>(type: "text", nullable: false),
                    token_gerado_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    url_saida_protegida = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_canais_chat_api", x => x.canal_id);
                    table.ForeignKey(
                        name: "FK_canais_chat_api_canais_canal_id",
                        column: x => x.canal_id,
                        principalTable: "canais",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "contato_identidades",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    empresa_id = table.Column<Guid>(type: "uuid", nullable: false),
                    contato_id = table.Column<Guid>(type: "uuid", nullable: false),
                    canal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id_externo = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    nome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    foto_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contato_identidades", x => x.id);
                    table.ForeignKey(
                        name: "FK_contato_identidades_canais_canal_id",
                        column: x => x.canal_id,
                        principalTable: "canais",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_contato_identidades_contatos_contato_id",
                        column: x => x.contato_id,
                        principalTable: "contatos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_contato_identidades_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "integracao_entregas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    empresa_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    canal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    destino_id = table.Column<Guid>(type: "uuid", nullable: true),
                    conversa_id = table.Column<Guid>(type: "uuid", nullable: true),
                    mensagem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    evento = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    corpo = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tentativas = table.Column<int>(type: "integer", nullable: false),
                    proxima_tentativa_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reservada_ate = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_status_http = table.Column<int>(type: "integer", nullable: true),
                    ultimo_erro = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finalizada_em = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integracao_entregas", x => x.id);
                    table.ForeignKey(
                        name: "FK_integracao_entregas_canais_canal_id",
                        column: x => x.canal_id,
                        principalTable: "canais",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_integracao_entregas_conversas_conversa_id",
                        column: x => x.conversa_id,
                        principalTable: "conversas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_integracao_entregas_empresas_empresa_id",
                        column: x => x.empresa_id,
                        principalTable: "empresas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_integracao_entregas_mensagens_mensagem_id",
                        column: x => x.mensagem_id,
                        principalTable: "mensagens",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_contato_identidades_canal_id_id_externo",
                table: "contato_identidades",
                columns: new[] { "canal_id", "id_externo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_contato_identidades_contato_id",
                table: "contato_identidades",
                column: "contato_id");

            migrationBuilder.CreateIndex(
                name: "IX_contato_identidades_empresa_id",
                table: "contato_identidades",
                column: "empresa_id");

            migrationBuilder.CreateIndex(
                name: "IX_integracao_entregas_canal_id",
                table: "integracao_entregas",
                column: "canal_id");

            migrationBuilder.CreateIndex(
                name: "IX_integracao_entregas_conversa_id_id",
                table: "integracao_entregas",
                columns: new[] { "conversa_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_integracao_entregas_empresa_id_canal_id_id",
                table: "integracao_entregas",
                columns: new[] { "empresa_id", "canal_id", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_integracao_entregas_mensagem_id",
                table: "integracao_entregas",
                column: "mensagem_id");

            migrationBuilder.CreateIndex(
                name: "IX_integracao_entregas_status_proxima_tentativa_em",
                table: "integracao_entregas",
                columns: new[] { "status", "proxima_tentativa_em" });

        }

        /// <summary>
        /// ATENÇÃO: reverter apaga dados que o modelo anterior não consegue guardar: as conversas
        /// (e mensagens) dos canais de API, os contatos sem telefone, as identidades, a fila de
        /// entregas e os próprios canais de API. As conversas de WhatsApp são mantidas.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "integracao_entregas");

            migrationBuilder.DropTable(
                name: "contato_identidades");

            migrationBuilder.DropTable(
                name: "canais_chat_api");

            migrationBuilder.DropTable(
                name: "empresa_sequencias");

            // Conversas voltam a apontar para a conta de WhatsApp do canal.
            migrationBuilder.AddColumn<Guid>(
                name: "whatsapp_conta_id",
                table: "conversas",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(@"
                UPDATE conversas c
                SET whatsapp_conta_id = w.id
                FROM whatsapp_contas w
                WHERE w.canal_id = c.canal_id;");

            // As que sobraram são de canais de API: não existem no modelo anterior (as mensagens saem em cascata).
            migrationBuilder.Sql("DELETE FROM conversas WHERE whatsapp_conta_id IS NULL;");

            migrationBuilder.AlterColumn<Guid>(
                name: "whatsapp_conta_id",
                table: "conversas",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_conversas_canais_canal_id",
                table: "conversas");

            migrationBuilder.DropIndex(
                name: "IX_conversas_canal_id",
                table: "conversas");

            migrationBuilder.DropIndex(
                name: "IX_conversas_contato_id_canal_id",
                table: "conversas");

            migrationBuilder.DropColumn(
                name: "canal_id",
                table: "conversas");

            migrationBuilder.DropColumn(
                name: "provider_chat_id",
                table: "conversas");

            migrationBuilder.CreateIndex(
                name: "IX_conversas_whatsapp_conta_id",
                table: "conversas",
                column: "whatsapp_conta_id");

            migrationBuilder.CreateIndex(
                name: "IX_conversas_contato_id_whatsapp_conta_id",
                table: "conversas",
                columns: new[] { "contato_id", "whatsapp_conta_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_conversas_whatsapp_contas_whatsapp_conta_id",
                table: "conversas",
                column: "whatsapp_conta_id",
                principalTable: "whatsapp_contas",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Contatos sem telefone não cabem no modelo anterior.
            migrationBuilder.Sql("DELETE FROM contatos WHERE telefone IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "telefone",
                table: "contatos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_mensagens_usuarios_enviada_por_usuario_id",
                table: "mensagens");

            migrationBuilder.DropIndex(
                name: "IX_mensagens_enviada_por_usuario_id",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "enviada_por_usuario_id",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "midia_mime",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "midia_nome",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "midia_tamanho",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "midia_url",
                table: "mensagens");

            migrationBuilder.AlterColumn<string>(
                name: "provider_message_id",
                table: "mensagens",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.DropForeignKey(
                name: "FK_whatsapp_contas_canais_canal_id",
                table: "whatsapp_contas");

            migrationBuilder.DropIndex(
                name: "IX_whatsapp_contas_canal_id",
                table: "whatsapp_contas");

            migrationBuilder.DropColumn(
                name: "canal_id",
                table: "whatsapp_contas");

            migrationBuilder.DropIndex(
                name: "IX_usuarios_empresa_id_numero",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "numero",
                table: "usuarios");

            migrationBuilder.CreateIndex(
                name: "IX_usuarios_empresa_id",
                table: "usuarios",
                column: "empresa_id");

            migrationBuilder.DropTable(
                name: "canais");
        }
    }
}
