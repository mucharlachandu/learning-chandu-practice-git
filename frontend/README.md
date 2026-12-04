# Frontend — Quillstone Digital Bank SPA

React 19 + TypeScript + Vite. `npm run dev` proxies `/api` to the API on `http://localhost:5018`.

- `src/api/client.ts`: fetch wrapper (antiforgery token, Problem Details → `ApiError`, idempotency keys)
- `src/auth/AuthContext.tsx`: session state and role flags
- `src/pages/{auth,customer,staff,admin}`: screens per role
- `e2e/`: Playwright journeys (`npx playwright test` starts API + Vite if they are not running)
