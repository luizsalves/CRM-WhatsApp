# SPEC-015 — Canais, canal de API, bots e webhooks de saída

## Título

Menu de Canais e três APIs de integração (canal de API, bots e webhooks de saída) no mesmo formato de mensagens usado pelo Jivo, para que integrações já feitas para ele funcionem no WhatsCRM trocando apenas o endereço

## Objetivo

Dar ao WhatsCRM as mesmas portas de integração que o Jivo oferece:

1. **Canal de API** (no Jivo: Chat API): um sistema externo entrega mensagens de clientes ao WhatsCRM e recebe as respostas dos atendentes.
2. **API de bots** (no Jivo: Bot API): um robô externo responde primeiro e passa a conversa para a equipe quando precisar.
3. **Webhooks de saída** (no Jivo: Webhooks API): o WhatsCRM avisa outros sistemas quando algo acontece em uma conversa ou em um contato.

E organizar as configurações como no Jivo, a partir de **Configurações → Canais**.

## Problema

- O dono do produto usa o Jivo hoje e quer substituí-lo pelo WhatsCRM sem refazer as integrações. No Jivo, a Chat API só existe no plano mais caro, e a integração com bots e os webhooks só a partir do plano intermediário.
- O WhatsCRM só conhece um tipo de origem de conversa: a conta de WhatsApp. `conversas.whatsapp_conta_id` é obrigatório e o envio chama o cliente da Meta diretamente. Não há como um sistema externo criar conversas nem receber respostas.
- Não existe nenhuma saída de eventos: outro sistema não consegue saber que uma conversa foi aceita ou encerrada.
- Não existe ponto de encaixe para um robô (inclusive de IA) atender antes da equipe.
- As configurações são uma página única com o formulário da Meta. Não há lista de canais.

## Decisão registrada

- A compatibilidade é de **formato**: mesmos campos JSON, mesmos tipos de evento, mesmos códigos HTTP e mesma forma de autenticar (segredo no endereço). O endereço do servidor é o do WhatsCRM.
- O WhatsCRM escreve a própria documentação, com as próprias palavras, e usa a própria identidade visual. O menu segue a mesma **organização** do Jivo, não a aparência.
- O que o Jivo tem e o WhatsCRM ainda não tem (telefonia, formulário offline do site, setores, categorias de cliente, negócios, tarefas) fica marcado nas tabelas de compatibilidade como "não se aplica" ou "depende de outra spec". Campos sem dado são enviados como `null`, nunca inventados.
- A entrega é em fases (seção Escopo). A fase 1 é o menu de Canais com o canal de API.

## Termos

| No Jivo | No WhatsCRM | Observação |
|---|---|---|
| Conta (`site_id`) | Empresa | `site_id` = número público da empresa |
| Canal (`widget_id`, `channel.id`) | Canal (`canais.chave`) | Conta de WhatsApp ou canal de API |
| Cliente, visitante (`client_id`, `visitor.number`) | Contato (`contatos.numero`) | |
| Chat (`chat_id`) | Atendimento (`conversas.atendimento_numero`) | Ver regra 4 |
| Operador, agente (`agent.id`) | Usuário (`usuarios.numero`) | |
| Departamento (`department`, `group`) | Setor | Ainda não existe; enviado como `null` |
| Provedor de bot | Bot (`bots`) | |

Outros termos: **integrador** é o sistema externo que fala com um canal de API. **Entrega** é uma chamada HTTP do WhatsCRM para um sistema externo, guardada em fila até dar certo ou esgotar as tentativas.

## Escopo

### Fase 1 — Canais e canal de API

- Tabela `canais`: toda conversa passa a pertencer a um canal. A conta de WhatsApp vira o detalhe de um canal do tipo `WHATSAPP`.
- Canal do tipo `CHAT_API`: endereço de entrada com segredo, endereço de saída do integrador, troca de segredo, ativar e desativar.
- Entrada de eventos do cliente: `text`, `photo`, `sticker`, `video`, `audio`, `document`, `location`, `start`, `stop`, `seen`, `typein` e resposta de `keyboard`.
- Saída de eventos do atendente: `text` e `seen`.
- Consulta de status do canal (`/status`): `1` com atendente online, `0` sem.
- Fila de entregas no PostgreSQL com tentativas, ordem por conversa e registro consultável.
- Cliente HTTP de saída protegido contra chamadas à rede interna.
- Presença de atendentes (quem está online).
- Número público por empresa para usuários (`usuarios.numero`).
- Contato sem telefone e identidade do contato por canal.
- Tela **Configurações → Canais**: lista, adicionar canal, configurações do canal de API e do WhatsApp.
- Documento para integradores em `docs/api/canal-de-api.md`.

### Fase 2 — Webhooks de saída e assinatura

- Cadastro de endereços por canal (eventos de conversa) e da empresa (eventos de CRM).
- Eventos `chat_accepted`, `chat_updated`, `chat_finished`, `client_updated`, `crm_client` e `crm_client_tag`.
- Número público de contatos e de atendimentos.
- Assinatura digital das chamadas de saída das três APIs (Ed25519), com troca de chave.

### Fase 3 — API de bots

- Cadastro de bots e vínculo com canais.
- Eventos `CLIENT_MESSAGE`, `BOT_MESSAGE` (`TEXT`, `MARKDOWN`, `BUTTONS`), `INVITE_AGENT`, `AGENT_UNAVAILABLE`, `AGENT_JOINED` e `CHAT_CLOSED`.
- Conversa "com o robô" na tela de Conversas e botão para a equipe assumir.

### Fase 4 — Complementos

- Avaliação do atendimento: `rate` (canal de API), `INIT_RATE` e `CLIENT_RATED` (bots), `chat.rate` (webhooks).
- Arquivos enviados pelo atendente e pelo bot (depende da spec de mídia).
- `keyboard` e `typein` do atendente, `stop` ao encerrar.
- Resposta dos webhooks com dados extras (`custom_data`, `contact_info`, `crm_link`, `enable_assign`) e o evento `chat_assigned`.
- Eventos `crm_deal`, `crm_pipeline` e `crm_task`, quando as SPEC-006 e SPEC-009 forem implementadas.

As fases 2 e 3 não dependem uma da outra e podem trocar de ordem.

## Fora do escopo

- Chat para site (widget), telefonia, e-mail, Instagram, Telegram e outros canais nativos. Qualquer um deles pode entrar pelo canal de API por meio de um adaptador externo.
- Conexão do WhatsApp por QR code (SPEC-013) e política de envio (SPEC-014). Esta spec só muda onde a conta de WhatsApp aparece no menu e a que canal a conversa pertence.
- Cadastro de usuários e permissões por função (SPEC-002), setores, respostas prontas, notas internas e relatórios.
- Download, armazenamento ou envio de arquivos pelo WhatsCRM: na fase 1 o arquivo recebido pelo canal de API fica como link para o endereço informado pelo integrador.
- Robô próprio do WhatsCRM (inclusive de IA). A API de bots é só a porta; o robô é um sistema externo.
- O token temporário opcional no cabeçalho `Authorization` descrito para bots.
- Eventos do Jivo sem equivalente: `call_event`, `offline_message`, `client_attribute_updated`, `crm_status`, `crm_organization`, união de tags e lista de bloqueio.

## Atores

- Administrador/Gestor da empresa: cria e configura canais, bots e webhooks; vê os endereços com segredo e o registro de entregas.
- Atendente/Profissional: atende conversas de qualquer canal; não vê segredos.
- Integrador: sistema externo que envia eventos de clientes a um canal de API e recebe os eventos dos atendentes.
- Provedor de bot: sistema externo que recebe as mensagens dos clientes e responde por eles.
- Sistema de destino de webhooks: recebe os avisos.
- Operador da plataforma: define limites e a configuração de rede.

## Entidades

### `canais` (nova)

| Campo | Tipo | Observações |
|---|---|---|
| id | uuid | PK |
| empresa_id | uuid | FK → empresas.id |
| tipo | varchar(20) | `WHATSAPP` ou `CHAT_API` |
| nome | varchar(100) | Nome exibido na lista e nas conversas |
| chave | varchar(20) | Identificador público, aleatório, único em toda a plataforma. Aparece nos endereços de integração e em `widget_id`/`channel.id`. Não é segredo |
| ativo | boolean | Canal inativo não recebe eventos nem envia |
| created_at, updated_at | timestamptz | |

Índices: único em `chave`; `(empresa_id, tipo)`.

### `canais_chat_api` (nova; detalhe do canal `CHAT_API`)

| Campo | Tipo | Observações |
|---|---|---|
| canal_id | uuid | PK e FK → canais.id (`CASCADE`) |
| token_hash | varchar(64) | SHA-256 em hexadecimal do segredo de entrada |
| token_protegido | text | O segredo, protegido com o mesmo mecanismo do token da Meta, para remontar o endereço na tela de configurações |
| token_gerado_em | timestamptz | |
| url_saida_protegida | text | nullable. Endereço do integrador para onde vão os eventos do atendente; guardado protegido porque costuma conter segredo |

### `whatsapp_contas` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| canal_id | uuid | **novo**. FK → canais.id, único. As contas existentes recebem um canal `WHATSAPP` criado na migração, com o `numero_exibicao` como nome |

### `conversas` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| canal_id | uuid | **novo**, obrigatório. FK → canais.id (`RESTRICT`). Preenchido na migração a partir da conta de WhatsApp |
| whatsapp_conta_id | — | **removido** depois de preencher `canal_id`. A conta é alcançada pelo canal |
| atendimento_numero | bigint | **novo (fase 2)**. Número do atendimento em curso, sequencial por empresa |
| atendimento_iniciado_em | timestamptz | **novo (fase 2)** |
| atendimento_por | varchar(10) | **novo (fase 3)**. `EQUIPE` (padrão) ou `BOT` |

O índice único `(contato_id, whatsapp_conta_id)` passa a ser `(contato_id, canal_id)`.

### `contatos` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| telefone | varchar(20) | passa a aceitar nulo. Continua obrigatório no cadastro manual e único por empresa quando preenchido |
| numero | bigint | **novo (fase 2)**. Sequencial por empresa; único em `(empresa_id, numero)` |

### `contato_identidades` (nova)

Quem é o contato dentro de um canal.

| Campo | Tipo | Observações |
|---|---|---|
| id | uuid | PK |
| empresa_id | uuid | FK → empresas.id |
| contato_id | uuid | FK → contatos.id (`CASCADE`) |
| canal_id | uuid | FK → canais.id (`CASCADE`) |
| id_externo | varchar(255) | O `sender.id` informado pelo integrador |
| nome | varchar(200) | nullable. Último nome informado |
| foto_url | varchar(2048) | nullable |
| created_at, updated_at | timestamptz | |

Índices: único em `(canal_id, id_externo)`; `(contato_id)`.

### `mensagens` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| enviada_por_usuario_id | uuid | nullable. FK → usuarios.id (`SET NULL`). Campo definido na SPEC-013; é criado aqui se ainda não existir |
| midia_url | varchar(2048) | **novo**, nullable. Link do arquivo recebido pelo canal de API |
| midia_nome | varchar(255) | **novo**, nullable |
| midia_mime | varchar(100) | **novo**, nullable |
| midia_tamanho | bigint | **novo**, nullable. Em bytes |
| bot_id | uuid | **novo (fase 3)**, nullable. FK → bots.id (`SET NULL`) |

### `usuarios` (alterada)

| Campo | Tipo | Observações |
|---|---|---|
| numero | bigint | **novo**. Sequencial por empresa; único em `(empresa_id, numero)`. É o `id` do atendente nas três APIs |

### `empresas` (alterada, fase 2)

| Campo | Tipo | Observações |
|---|---|---|
| numero | bigint | **novo**. Sequencial na plataforma. É o `site_id` |

### `empresa_sequencias` (nova)

| Campo | Tipo | Observações |
|---|---|---|
| empresa_id | uuid | PK composta; FK → empresas.id (`CASCADE`) |
| nome | varchar(30) | PK composta. `USUARIO`, `CONTATO`, `ATENDIMENTO`... |
| ultimo_valor | bigint | |

### `integracao_entregas` (nova)

| Campo | Tipo | Observações |
|---|---|---|
| id | bigint | PK, gerado pelo banco. Também é o `Webhook-Id` da assinatura |
| empresa_id | uuid | FK → empresas.id |
| tipo | varchar(20) | `CHAT_API`, `WEBHOOK` ou `BOT` |
| canal_id | uuid | nullable. FK → canais.id (`CASCADE`) |
| destino_id | uuid | nullable. Webhook ou bot de destino (fases 2 e 3) |
| conversa_id | uuid | nullable. FK → conversas.id (`CASCADE`). Define a ordem (regra 14) |
| mensagem_id | uuid | nullable. FK → mensagens.id (`CASCADE`). Mensagem cujo status depende desta entrega |
| evento | varchar(50) | Nome do evento, para filtro e suporte |
| corpo | text | O JSON exatamente como será enviado |
| status | varchar(20) | `PENDENTE`, `ENTREGUE` ou `FALHOU` |
| tentativas | int | |
| proxima_tentativa_em | timestamptz | |
| reservada_ate | timestamptz | nullable. Reserva temporária de quem está enviando |
| ultimo_status_http | int | nullable |
| ultimo_erro | varchar(300) | nullable. Texto técnico curto, sem o corpo da resposta |
| created_at | timestamptz | |
| finalizada_em | timestamptz | nullable |

Índices: `(status, proxima_tentativa_em)`; `(conversa_id, id)`; `(empresa_id, canal_id, id)`.

### Fases 2 e 3 (estrutura resumida; os campos de tela serão fechados antes de cada fase)

- `webhooks_saida`: `id`, `empresa_id`, `canal_id` (nulo = eventos de CRM da empresa), `url_protegida`, `eventos` (lista; vazia = todos), `ativo`, datas.
- `empresa_chaves_assinatura`: `id`, `empresa_id`, `chave_publica`, `chave_privada_protegida`, `ativa_desde`, `expira_em` (preenchido na chave anterior durante a troca).
- `bots`: `id`, `empresa_id`, `nome`, `chave`, `url_provedor_protegida`, `token_protegido`, `token_hash`, `ativo`, datas. `canais.bot_id` (nullable) liga o bot aos canais.

### `webhook_eventos` (sem mudança de estrutura)

Os eventos de entrada do canal de API são gravados aqui, com `provider_event_id` no formato da regra 9. O evento `typein` não é gravado.

## Relacionamentos

- `Empresa 1 — N Canal`.
- `Canal (WHATSAPP) 1 — 1 WhatsappConta`; `Canal (CHAT_API) 1 — 1 CanalChatApi`.
- `Canal 1 — N Conversa`; `Contato 1 — N Conversa` (uma por canal).
- `Contato 1 — N ContatoIdentidade`; `Canal 1 — N ContatoIdentidade`.
- `Usuario 1 — N Mensagem` por `enviada_por_usuario_id`.
- `Conversa 1 — N IntegracaoEntrega`; `Mensagem 1 — N IntegracaoEntrega`.

## Regras

### Base

1. Toda conversa pertence a exatamente um canal. Um contato tem no máximo uma conversa por canal; uma nova mensagem em conversa `RESOLVIDA` reabre a mesma conversa (como na SPEC-005).
2. A empresa de qualquer chamada de integração é a do canal, do bot ou do webhook identificado pelo endereço. Nenhum campo do corpo (`site_id`, `widget_id` ou outro) é aceito como prova de empresa.
3. Identificadores expostos nas APIs: `usuarios.numero`, `contatos.numero`, `conversas.atendimento_numero` e `empresas.numero` são números; `canais.chave` é texto. Os `uuid` internos não aparecem nas APIs de integração, com exceção de `message.id` nos eventos do atendente.
4. Atendimento: começa quando a conversa é criada ou reaberta e termina quando ela vai para `RESOLVIDA`. Cada atendimento recebe um número novo, que é o `chat_id` dos bots e dos webhooks. Um `chat_id` de atendimento já encerrado não é aceito.
5. Os números por empresa saem de `empresa_sequencias` em uma única instrução atômica, na mesma transação do registro que os recebe. Registros existentes são numerados na migração, por ordem de criação.
6. Presença: um usuário está online enquanto tiver pelo menos uma conexão aberta com o hub de conversas. "Há atendente online" significa pelo menos um usuário ativo da empresa online. A presença fica em memória, o que vale para uma instância da API; com mais de uma instância a implementação passa a registrar no banco.

### Canal de API — entrada

7. Endereço de entrada: `POST /api/integracoes/chat/{chave}/{token}`. O canal é localizado pela `chave` e o `token` é comparado pelo hash em tempo constante. Canal inexistente, inativo ou token errado respondem `404` sem distinguir o caso.
8. Corpo: JSON UTF-8 com `sender` (obrigatório, com `id` de 1 a 255 caracteres), `message` (obrigatório, com `type`) e `recipient` (opcional, ignorado). Limite de 64 KB.
9. Repetição: quando `message.id` vem preenchido, o par (canal, `message.id`) só é processado uma vez; a repetição responde `200` sem efeito. A chave gravada é `capi:{chave}:{40 primeiros caracteres do SHA-256 de message.id}`.
10. Contato do evento, nesta ordem: identidade existente para (canal, `sender.id`); senão contato da empresa com o mesmo telefone, quando `sender.phone` é um telefone válido; senão contato novo. O nome do contato novo é `sender.name` ou, na falta, "Cliente" seguido dos 6 primeiros caracteres de `sender.id`. Telefone e e-mail inválidos são ignorados, sem rejeitar o evento.
11. Em eventos seguintes, nome, telefone e e-mail informados só preenchem campos vazios do contato. O que alguém editou no WhatsCRM nunca é sobrescrito.
12. Efeito por tipo de evento:

| `message.type` | Efeito |
|---|---|
| `text` | Mensagem de entrada `TEXTO`. `text` obrigatório, até 4096 caracteres |
| `photo`, `sticker`, `video`, `audio`, `document` | Mensagem de entrada com o tipo correspondente (`sticker` vira `IMAGEM`). `file` obrigatório, `http` ou `https`, até 2048 caracteres. `text` é a legenda. O WhatsCRM guarda o link e não baixa o arquivo |
| `location` | Mensagem `LOCALIZACAO` com `latitude` (−90 a 90) e `longitude` (−180 a 180) |
| `keyboard` | Resposta a opções: vira mensagem `TEXTO` com o `text` (ou `title`, ou `id`) de cada opção escolhida |
| `start` | Garante contato e conversa aberta, sem criar mensagem |
| `stop` | Conversa vai para `RESOLVIDA` |
| `seen` | A mensagem de saída com aquele `id` vai para `LIDA` |
| `typein` | Aviso "digitando" em tempo real para a equipe. Nada é gravado |
| `rate` | Fase 4. Até lá é aceito e fica só no registro de eventos |
| outro | `400` com a descrição do erro |

13. Toda mensagem de entrada soma em não lidas, atualiza a prévia da conversa, reabre a conversa `RESOLVIDA` e dispara `novaMensagem` no grupo da empresa, como as mensagens do WhatsApp.

### Canal de API — saída

14. A resposta do atendente em conversa de canal de API é gravada como `ENVIANDO` e entra na fila de entregas na mesma transação. As entregas da mesma conversa saem em ordem: uma entrega pendente segura as seguintes daquela conversa.
15. Formato do evento do atendente:

```json
{
  "sender": { "id": "3", "name": "Ana Souza", "email": "ana@escritorio.com.br" },
  "recipient": { "id": "id-do-cliente-no-integrador" },
  "message": { "type": "text", "id": "0b6f2c1e-…", "text": "Bom dia!", "date": 1766338920 }
}
```

16. Resultado da entrega: `2xx` → entrega `ENTREGUE` e mensagem `ENVIADA`. `4xx` → sem nova tentativa; entrega e mensagem `FALHOU`. Qualquer outro código, erro de conexão ou tempo esgotado (10 segundos) → nova tentativa em 5, 20 e 60 segundos; esgotadas, entrega e mensagem `FALHOU`.
17. Canal sem endereço de saída configurado: a resposta do atendente é recusada com `409` e a mensagem não é criada.
18. Quando o atendente abre a conversa e as não lidas são zeradas, sai um evento `seen` com o `id` da última mensagem de entrada que tenha `id`. Falha nesse evento não gera aviso ao atendente.
19. Mudança de status de mensagem causada por entrega ou por `seen` dispara `mensagemAtualizada` no grupo da empresa.

### Canal de API — status e limites

20. `GET /api/integracoes/chat/{chave}/{token}/status` responde `200` com o corpo `1` quando há atendente online e `0` quando não há.
21. Limite de entrada por canal: 300 chamadas por minuto. Acima disso a resposta é `503` com `Retry-After`, porque o protocolo manda o integrador desistir em `4xx` e tentar de novo nos demais códigos.
22. Trocar o segredo invalida o anterior na hora. O endereço completo só é exibido para Administrador e Gestor.

### Chamadas de saída (as três APIs)

23. Só `https`. `http` é aceito apenas quando a configuração `Integracoes:PermitirHttp` está ligada, para desenvolvimento.
24. O destino não pode ser a rede interna: são recusados endereços de loopback, privados, de link local, CGNAT, multicast e os nomes internos do Docker. A checagem é feita no IP efetivamente conectado, não só no nome. Redirecionamentos não são seguidos.
25. Da resposta são lidos no máximo 64 KB. O corpo da resposta não é gravado na fila.
26. Entregas finalizadas são apagadas depois de 30 dias.

### Webhooks de saída (fase 2)

27. Cada chamada é um `POST` com JSON. Eventos de conversa trazem `event_name` na raiz; eventos de CRM trazem `site_id`, `event_type` e `event.event_name`.
28. Gatilhos:

| Evento | Quando |
|---|---|
| `chat_accepted` | A conversa ganha responsável: atribuição manual ou primeira resposta de um atendente em atendimento sem responsável, que passa a ser dele |
| `chat_updated` | Nome, telefone ou e-mail do contato mudam com atendimento aberto |
| `chat_finished` | A conversa vai para `RESOLVIDA`. Leva as mensagens do atendimento (no máximo as 500 últimas) e os atendentes que participaram |
| `client_updated` | Dados do contato, responsável ou tags mudam fora de atendimento |
| `crm_client` | `created_client`, `updated_client`, `deleted_client`, `assigned_agent_to_client`, `updated_client_contacts`, `changed_client_company` |
| `crm_client_tag` | `created_client_tag`, `updated_client_tag`, `deleted_client_tag` |

29. Campos do Jivo sem dado no WhatsCRM (`session`, `page`, `analytics`, `department`, `status`, `user_token`) vão como `null`. `organization` leva `{ "id": null, "name": contatos.empresa_nome }` quando o contato tem empresa.
30. Entrega: `2xx` conclui. Qualquer outro resultado tenta de novo em 1 minuto, 10 minutos e 1 hora. Um endereço com 50 falhas seguidas é desativado e o administrador é avisado na tela.
31. Assinatura, quando ligada pela empresa, vale para as chamadas de saída das três APIs. Cabeçalhos: `Webhook-Id` (número da entrega), `Webhook-Timestamp` (segundos Unix) e `Webhook-Signature` (`v1a,` seguido da assinatura em base64). O conteúdo assinado é `{Webhook-Id}.{Webhook-Timestamp}.{corpo}`, com Ed25519. A chave pública é exibida como `whpk_` seguido da chave em base64.
32. Troca de chave: por 24 horas as chamadas levam duas assinaturas, separadas por espaço (chave nova e anterior). Depois só a nova. Nova troca só depois dessas 24 horas.

### API de bots (fase 3)

33. Endereços: o WhatsCRM chama `POST {url_provedor}/{token}`; o provedor chama `POST /api/integracoes/bot/{chave}/{token}`. O token é o informado pelo provedor no cadastro do bot.
34. Um atendimento novo em canal com bot ativo começa com `atendimento_por = BOT`. Cada mensagem do cliente gera `CLIENT_MESSAGE` para o provedor, com tempo limite de 3 segundos e 2 novas tentativas. Se as três falharem, o atendimento passa para a equipe.
35. `BOT_MESSAGE` só é aceito para atendimento em curso com `atendimento_por = BOT` em canal ligado àquele bot. O texto sai pelo canal da conversa e é gravado como mensagem de saída com `bot_id`. `MARKDOWN` usa o campo `text`. `BUTTONS` vira o título seguido das opções numeradas quando o canal não tem botões.
36. `INVITE_AGENT`: com atendente online o atendimento passa para a equipe e a conversa é destacada na fila; sem atendente online o provedor recebe `AGENT_UNAVAILABLE` e o bot continua.
37. Quando um atendente assume, o provedor recebe `AGENT_JOINED` e `CHAT_CLOSED`. Quando a conversa vai para `RESOLVIDA` ainda com o bot, recebe `CHAT_CLOSED`. Qualquer atendente pode assumir uma conversa que está com o bot.
38. Erros para o provedor: JSON `{ "error": { "code", "message" } }` com `invalid_client` (`401`), `invalid_request` (`400`), além de `404`, `405` e `429`.

## Compatibilidade por evento

### Canal de API

| Direção | Evento | Fase |
|---|---|---|
| Cliente → WhatsCRM | `text`, `photo`, `sticker`, `video`, `audio`, `document`, `location`, `start`, `stop`, `seen`, `typein`, resposta de `keyboard` | 1 |
| Cliente → WhatsCRM | `rate` | 4 |
| Atendente → integrador | `text`, `seen` | 1 |
| Atendente → integrador | `photo`, `video`, `audio`, `document`, `location`, `keyboard`, `typein`, `stop` | 4 |

Campos de `sender` usados na fase 1: `id`, `name`, `phone`, `email`, `photo`. Os demais (`url`, `invite`, `group`, `intent`, `crm_link`) são aceitos e ignorados.

### API de bots

| Direção | Evento | Fase |
|---|---|---|
| WhatsCRM → provedor | `CLIENT_MESSAGE`, `AGENT_UNAVAILABLE`, `AGENT_JOINED`, `CHAT_CLOSED` | 3 |
| Provedor → WhatsCRM | `BOT_MESSAGE` (`TEXT`, `MARKDOWN`, `BUTTONS`), `INVITE_AGENT` | 3 |
| Provedor → WhatsCRM | `BOT_MESSAGE` (`PHOTO`, `VIDEO`, `AUDIO`, `VOICE`, `DOCUMENT`, `LOCATION`), `INIT_RATE` | 4 |
| WhatsCRM → provedor | `CLIENT_RATED` | 4 |

### Webhooks de saída

| Evento | Situação |
|---|---|
| `chat_accepted`, `chat_updated`, `chat_finished`, `client_updated` | Fase 2 |
| `crm_client`, `crm_client_tag` | Fase 2 |
| `chat_assigned` e dados extras na resposta | Fase 4 |
| `crm_deal`, `crm_pipeline`, `crm_task` | Com as SPEC-006 e SPEC-009 |
| `call_event`, `offline_message`, `client_attribute_updated`, `crm_status`, `crm_organization` | Não se aplica |

## Permissões

| Ação | Administrador | Gestor | Profissional | Atendente |
|---|---|---|---|---|
| Ver a lista de canais (nome, tipo, ativo) | Sim | Sim | Sim | Sim |
| Criar, editar, ativar, desativar canal | Sim | Sim | Não | Não |
| Ver endereço com segredo e trocar o segredo | Sim | Sim | Não | Não |
| Ver o registro de entregas | Sim | Sim | Não | Não |
| Cadastrar bots, webhooks e chave de assinatura | Sim | Sim | Não | Não |
| Atender conversas de qualquer canal | Sim | Sim | Sim | Sim |

Os endereços públicos de integração não usam JWT: a autorização é o segredo do endereço.

## Endpoints

### Gestão (JWT)

| Método | Rota | Descrição |
|---|---|---|
| GET | `/api/canais` | Lista os canais da empresa |
| POST | `/api/canais/chat-api` | Cria canal de API. Corpo: `nome`, `urlSaida` (opcional) |
| GET | `/api/canais/{id}` | Detalhe. Para Administrador e Gestor inclui `urlEntrada`, `urlStatus` e `urlSaida` |
| PUT | `/api/canais/{id}` | Altera `nome`, `ativo` e, no canal de API, `urlSaida` |
| POST | `/api/canais/{id}/chat-api/novo-token` | Troca o segredo e devolve os novos endereços |
| GET | `/api/canais/{id}/entregas` | Últimas entregas do canal (paginado) |

`/api/whatsapp-contas` continua como está; ao salvar a conta, o canal `WHATSAPP` é criado ou atualizado junto. As respostas de conversa trocam `whatsappContaId` por `canalId`, `canalTipo` e `canalNome`.

Fases 2 e 3: `/api/webhooks-saida`, `/api/integracoes/assinatura` (ver chave pública, ligar, trocar) e `/api/bots`, no mesmo padrão.

### Integração (segredo no endereço)

| Método | Rota | Fase | Quem chama |
|---|---|---|---|
| POST | `/api/integracoes/chat/{chave}/{token}` | 1 | Integrador |
| GET | `/api/integracoes/chat/{chave}/{token}/status` | 1 | Integrador |
| POST | `/api/integracoes/bot/{chave}/{token}` | 3 | Provedor de bot |

Respostas do canal de API: `200` aceito (corpo `{"result":"ok"}`); `400`, `404`, `413` rejeitado, com descrição em `text/plain`; `503` tente de novo.

## Fluxo backend

### Entrada pelo canal de API

1. O controller lê o corpo bruto (até 64 KB) e chama o serviço; não há regra no controller.
2. O serviço localiza o canal pela `chave`, confere o token (regra 7) e valida o corpo (regra 8).
3. Para evento com `message.id`, grava `webhook_eventos`; se a chave já existe, responde `200`.
4. Resolve contato e identidade (regras 10 e 11) e a conversa do canal (regra 1).
5. Aplica o efeito do tipo (regra 12), salva, marca o evento como processado e avisa a equipe pelo SignalR.
6. O processamento de "mensagem recebida" (contato → conversa → mensagem → aviso) fica em um serviço único, usado também pelo webhook da Meta e, depois, pelo da Evolution (SPEC-013).

### Saída

1. `ConversaService.EnviarMensagemAsync` escolhe o caminho pelo tipo do canal: `WHATSAPP` continua pelo cliente da Meta; `CHAT_API` grava a mensagem e a entrega na mesma transação e acorda o processo de entregas.
2. O processo de entregas (`BackgroundService`) acorda por sinal interno ou a cada 5 segundos, reserva um lote de entregas vencidas respeitando a ordem por conversa, envia, e grava o resultado (regra 16).
3. A reserva expira sozinha (`reservada_ate`), de modo que uma entrega não fica presa se o processo cair no meio.

## Fluxo frontend

### Menu

Configurações passa a ter um menu lateral próprio, na mesma organização do Jivo:

- **Canais** (fase 1)
- **Equipe** (entra com a SPEC-002)
- **Webhooks** e **Chave de assinatura** (fase 2), dentro das configurações de cada canal e em uma página da empresa para os eventos de CRM
- **Bots** (fase 3)

Só aparecem itens que funcionam. A lista acima será conferida com as telas do Jivo que o dono do produto usa hoje.

### Canais

1. A página lista os canais em cartões: ícone do tipo, nome, tipo, situação (ativo/inativo; no WhatsApp, o número) e o botão **Configurações**.
2. **Adicionar canal** abre a escolha do tipo: "WhatsApp — API oficial" e "Canal de API".
3. Canal de API: pede o nome, cria e abre as configurações.
4. Configurações do canal de API: nome; endereço para enviar eventos ao WhatsCRM e endereço de status, com botão de copiar; campo do endereço do sistema externo; **Gerar novo segredo** com confirmação; ativar/desativar; lista das últimas entregas com data, evento, situação e código HTTP.
5. Configurações do canal de WhatsApp: o formulário atual da Meta.

### Conversas

- Cada conversa mostra o canal (ícone e nome).
- Mensagem com arquivo mostra o tipo, o nome do arquivo e o link "Abrir arquivo", que abre em nova aba. Só links `http` e `https` viram link.
- "Digitando..." aparece por até 6 segundos depois do último aviso.
- Conversa de canal sem endereço de saída mostra o aviso "Configure o endereço do sistema externo para responder" no lugar do campo de texto.

## UX desktop

Menu lateral de Configurações fixo à esquerda da área de conteúdo. Cartões de canal em grade. Endereços em campo de leitura com botão de copiar e confirmação visual.

## UX mobile

O menu de Configurações vira uma barra de abas no topo. Cartões em coluna única. Endereços longos quebram linha e o botão de copiar fica abaixo. A lista de entregas vira lista de cartões.

## Segurança

- Empresa sempre resolvida pelo endereço de integração (regra 2); nunca por campo do corpo.
- Segredos gerados no servidor, com 32 bytes aleatórios. No banco ficam o hash (para conferir) e a versão protegida (para exibir a quem pode).
- O segredo faz parte do endereço, por compatibilidade. Por isso o Nginx não registra o caminho completo das rotas `/api/integracoes/` e a aplicação nunca escreve o token em log.
- Chamadas de saída protegidas contra acesso à rede interna (regras 23 a 25).
- O link de arquivo vindo do integrador é tratado como dado não confiável: não é baixado pelo servidor, não é carregado automaticamente na tela e só vira link se for `http` ou `https`.
- O e-mail do atendente vai no evento de saída, como no Jivo. É dado da própria empresa indo para um sistema que a própria empresa configurou.
- A chave privada de assinatura (fase 2) fica protegida e nunca sai por nenhum endpoint.
- Erros para o integrador não trazem stack trace nem nomes internos.

## Infraestrutura

- Nginx: `location /api/integracoes/` com `access_log` em formato sem o caminho da requisição e `client_max_body_size 64k`.
- Configuração: `Integracoes:UrlPublicaBase` (para montar os endereços exibidos), `Integracoes:PermitirHttp` (padrão desligado).
- Nenhum serviço novo no Docker Compose. A fila usa o PostgreSQL existente.

## Performance

- Entrada: uma consulta pelo canal (índice único em `chave`), uma pela identidade e a gravação. Sem chamada externa no caminho da requisição.
- Fila: leitura por `(status, proxima_tentativa_em)`; lote de até 20 entregas; até 4 envios em paralelo, nunca dois da mesma conversa.
- O processo de entregas não mantém transação aberta durante a chamada HTTP.
- `typein` não toca no banco depois de validar o canal (cache de 30 segundos do canal em memória).

## Erros

| Situação | Resposta |
|---|---|
| Canal inexistente, inativo ou token errado | `404`, sem detalhe |
| JSON inválido, `sender.id` ou `message.type` ausente, tipo desconhecido, campo obrigatório do tipo ausente | `400` com descrição em texto |
| Corpo acima de 64 KB | `413` |
| Limite de chamadas excedido | `503` com `Retry-After` |
| Falha interna | `500` com mensagem genérica |
| Atendente responde em canal sem endereço de saída | `409` com `{ "mensagem": "..." }` |
| Endereço de saída inválido ou apontando para rede interna, ao salvar | `400` com `{ "mensagem": "..." }` |
| Entrega esgotou as tentativas | Mensagem `FALHOU`, visível na conversa e no registro de entregas |

## Critérios de aceite

Fase 1:

- [ ] A empresa que já tinha conta de WhatsApp vê essa conta como um canal em Configurações → Canais, e as conversas antigas continuam abrindo.
- [ ] Criar um canal de API mostra o endereço de entrada e o de status.
- [ ] Um `POST` com `text` no endereço de entrada cria contato, conversa e mensagem, e a conversa aparece em tempo real.
- [ ] O mesmo `POST` repetido com o mesmo `message.id` não duplica a mensagem.
- [ ] A resposta do atendente chega ao endereço de saída no formato da regra 15 e a mensagem passa a `ENVIADA`.
- [ ] Com o destino fora do ar, há 3 novas tentativas e a mensagem termina `FALHOU`.
- [ ] `seen` do integrador marca a mensagem como `LIDA`.
- [ ] `/status` devolve `1` com um atendente conectado e `0` sem ninguém.
- [ ] Token errado, canal inativo e canal inexistente devolvem `404`.
- [ ] Um token de outra empresa nunca dá acesso a dados da primeira.
- [ ] Endereço de saída `http://localhost`, `http://10.0.0.5` ou `https://postgres` é recusado.
- [ ] Atendente e Profissional não veem endereço com segredo.
- [ ] A tela de Canais funciona em celular.

## Testes

- Serviço de entrada: cada tipo de evento; repetição; contato por identidade, por telefone e novo; telefone inválido; reabertura de conversa; tipo desconhecido.
- Autenticação do endereço: token errado, canal inativo, canal de outra empresa.
- Saída: criação da entrega na resposta do atendente; canal sem endereço de saída; resultado `2xx`, `4xx`, `5xx` e tempo esgotado; ordem por conversa; `seen`.
- Validador de destino: `https` público aceito; loopback, faixas privadas, link local e nomes internos recusados.
- Numeração: sequência por empresa sem repetir e independente entre empresas.
- Isolamento: canais, entregas e identidades de uma empresa nunca aparecem para outra.
- Migração: revisada com dados de exemplo (conta de WhatsApp existente vira canal; conversas apontam para o canal).

## Riscos e pontos a validar na implementação

| Ponto | Situação |
|---|---|
| Formato exato dos eventos | Tirado da documentação pública do Jivo (Chat API, Bot API, Webhooks e guia de assinatura), lida em 21/12/2026. Só o teste com a integração real do dono do produto confirma os detalhes que a documentação não cobre |
| Valor de `channel.type` para cada canal | A documentação só mostra `widget`. O WhatsCRM usa `whatsapp` e `chat_api`; ajustar se a integração real esperar outro valor |
| Evento ao assumir a conversa do bot | A documentação de desenvolvedor cita `CHAT_CLOSED`; o artigo de ajuda cita `AGENT_JOINED`. A regra 37 envia os dois |
| Ed25519 no .NET 10 | A biblioteca padrão não traz Ed25519 isolado (conferido no SDK 10.0.116). A fase 2 precisa de uma biblioteca; avaliar BouncyCastle |
| Persistência das chaves de proteção de dados | Os segredos protegidos só continuam legíveis se as chaves do ASP.NET Data Protection sobreviverem à troca do contêiner. Conferir na fase 1, porque o token da Meta já depende disso |
| Uso do nome do Jivo | A compatibilidade pode ser descrita; o nome e a marca não devem aparecer como se houvesse vínculo. Revisar o texto comercial antes de publicar |
| Presença em memória | Vale para uma instância da API (regra 6) |

## Impacto em specs anteriores

- **SPEC-004 e SPEC-005**: a conversa passa a apontar para `canal_id`; a conta de WhatsApp é o detalhe de um canal. O envio escolhe o caminho pelo tipo do canal.
- **SPEC-003**: o telefone do contato passa a aceitar nulo para contatos criados por canal de API.
- **SPEC-013**: `provedor`, instância e status de conexão continuam em `whatsapp_contas`. `conversas.provider_chat_id` continua valendo. O serviço único de "mensagem recebida" previsto lá é criado aqui (fluxo de entrada, passo 6). A conexão por QR code vira mais um tipo em "Adicionar canal".
- **SPEC-014**: a política de envio se aplica a canais `WHATSAPP`. Em canal de API a empresa só responde a quem já escreveu, porque não existe endpoint para iniciar conversa.
- **SPEC-002**: quando houver cadastro de usuários, cada usuário novo recebe `numero` (regra 5) e o item Equipe entra no menu de Configurações.
- **SPEC-006 e SPEC-009**: ao serem implementadas, publicam `crm_deal`, `crm_pipeline` e `crm_task` pela fila desta spec.
