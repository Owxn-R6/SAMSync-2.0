# SAMSync 2.0 — Local Web Application Framework

Local **React + TypeScript + Vite** webpage and **C# / .NET 8 Web API** skeleton mimicking the existing `new_SAMSync` (`v1.1.0.6`) Power Platform environment.

> **Current Milestone Scope:** Core webpage shell, domain views, and 5-role RBAC (`Admin`, `Consultant`, `Support`, `CJT`, `ReadOnly`). Automation flows, database containerization, and third-party external API integrations (ServiceNow, M365, Flexera) are intentionally omitted at this stage.

---

## Folder Structure

```text
SAMSync 2.0/
├── SamSync.sln
├── frontend/                   # React + TypeScript + Vite local web app
│   ├── src/
│   │   ├── api/                # API client with automatic local sample fallback
│   │   ├── auth/               # Dev role switcher & RBAC helpers
│   │   ├── components/         # Layout shell mimicking new_SAMSync SiteMap
│   │   ├── data/               # Sample SAMSync dataset for instant local preview
│   │   └── pages/              # All 11 domain screens
│   └── package.json
└── backend/
    └── SamSync.Api/            # C# / .NET 8 Web API with 5-role RBAC + in-memory store
        ├── Auth/               # Roles, DevAuthHandler, AuthorizationPolicies
        ├── Controllers/        # REST endpoints with [Authorize(Policy = ...)]
        ├── Data/               # InMemoryStore seeded with SAMSync sample records
        ├── Models/             # Normalized domain entities (fixing Power Platform debt)
        └── Program.cs
```

---

## Running the Webpage Locally

### Frontend (runs right now with Node.js)
```powershell
cd frontend
npm.cmd install
npm.cmd run dev
```
Open the URL printed by Vite (typically `http://localhost:5173`). When the `.NET` API is not running, the webpage automatically switches to **Local Demo Mode** using realistic sample data so every tab, drawer, filter, and role switch works immediately.

*(Note: If PowerShell blocks `npm.ps1`, use `npm.cmd`.)*

### Backend API (once .NET 8 SDK is installed)
```powershell
dotnet run --project backend/SamSync.Api
```
The Vite dev server proxies `/api/*` to `http://localhost:5000`.
