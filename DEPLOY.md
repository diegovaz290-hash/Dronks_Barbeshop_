# Publicar a Dronks Barbeshop na internet (endereço fixo)

A aplicação inteira (site, serviços, agendar e painel `/admin.html`) roda em **um único container**. Você precisa de: (1) esse container e (2) um PostgreSQL.

## Variáveis que SEMPRE devem ser definidas na hospedagem
| Variável | Valor |
|---|---|
| `DATABASE_URL` | endereço do PostgreSQL (a plataforma fornece), ou `ConnectionStrings__Postgres` |
| `Jwt__Key` | texto aleatório com 64+ caracteres (só letras/números) |
| `Admin__Email` | e-mail do administrador |
| `Admin__InitialPassword` | senha FORTE do administrador (vale a cada reinício) |
| `WhatsApp__Number` | ex.: `5581999999999` |
| `BehindProxy` | `true` (já vem no Dockerfile) |

Pasta que precisa de **volume persistente**: `/app/wwwroot/uploads` (fotos dos barbeiros e logotipo). Sem volume, as imagens somem a cada novo deploy.

## Caminho A — plataforma na nuvem (Railway, Render, Fly.io...)
1. Coloque esta pasta num repositório **privado** do GitHub (`.gitignore` já deve excluir `bin/`, `obj/`, `uploads/`; NÃO envie senhas reais no appsettings.json).
2. Na plataforma: **New project → Deploy from GitHub** e escolha o repositório. Ela detecta o `Dockerfile` sozinha.
3. Adicione um **PostgreSQL** ao projeto e copie/ligue a variável `DATABASE_URL` no serviço da API.
4. Cadastre as demais variáveis da tabela acima.
5. Adicione um **volume** montado em `/app/wwwroot/uploads`.
6. Gere o domínio público (ex.: `dronks.up.railway.app`) ou aponte o seu domínio. HTTPS já vem ligado.
7. Teste: `https://SEU-ENDERECO/api/health` deve mostrar `"database":"conectado"`. Painel: `https://SEU-ENDERECO/admin.html`.
(Os nomes dos botões mudam de plataforma para plataforma; confira os planos e preços no site de cada uma.)

## Caminho B — servidor próprio (VPS Linux com Docker)
1. Aponte o domínio (registro DNS tipo A) para o IP do servidor.
2. Copie esta pasta para o servidor, rode `cp .env.example .env` e edite o `.env`.
3. `docker compose -f docker-compose.prod.yml up -d --build`
4. O Caddy emite o HTTPS sozinho. Acesse `https://SEU-DOMINIO/`.

## Depois de publicar
- Entre em `/admin.html`, aba **Barbearia** (logotipo, nome) e **Equipe** (barbeiros e fotos).
- Faça **backup** do banco (`pg_dump`) e do volume `uploads`.
- Para atualizar: envie o código novo e faça novo deploy (o banco é preservado).
