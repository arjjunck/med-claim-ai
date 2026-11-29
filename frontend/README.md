# MediClaim AI web app (Next.js App Router)

Pages: landing, login, register, dashboard, documents, claims, chat, and **review** (the compliance
agent's findings with human accept/override).

- `app/` - routes. Each page renders a view from `src/views` in the browser only (`ssr: false`):
  the views were written as a single-page app and read the JWT from `localStorage` while rendering.
- `app/api/[...path]` and `app/agent/[...path]` - a runtime proxy to the .NET API and the compliance
  agent. Upstreams come from `API_UPSTREAM` / `AGENT_UPSTREAM` per request, so one image works in Docker
  Compose and Azure. Bodies are streamed (PDF uploads, server-sent events).
- `src/api` - typed fetch clients; `src/components` - shared UI.

```bash
npm ci
API_UPSTREAM=http://localhost:5050 AGENT_UPSTREAM=http://localhost:3001 npm run dev   # http://localhost:3000
npm run build && npm run typecheck && npm run lint
```

Migrated from Vite + React Router: `src/pages` became `src/views` (a `pages` folder would switch Next.js to
the Pages Router), `Link to` became `Link href`, `useNavigate` / `useLocation` became `useRouter` /
`usePathname`, and the nginx proxy became the route-handler proxy.
