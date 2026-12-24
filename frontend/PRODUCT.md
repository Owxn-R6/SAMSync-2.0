# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Users

- **Primary Users (20–40 internal Softcat staff maximum):**
  - **SAM Consultants:** Deliver Snow & Flexera/Atlas Healthchecks and Buildsheets, manage Consultancy Projects and Tasks, update SMACC/Atlas assessment modules, and collaborate via project comments and file attachments.
  - **SAM Support & Intelligence Analysts:** Triage HOT Customer escalations, review hosted server health telemetry, resolve support cases, reconcile ServiceNow account mappings, and track product renewal exposures.
  - **CJT (Commercial & Billing Operations):** Track chargeable consultancy hours, order/PO/SOW references, invoicing status, and revenue/gross profit.
  - **System Administrators & Read-Only Stakeholders:** Manage least-privilege RBAC roles, customize internal page announcements/views via Page Studio, and export renewal/account reports.

## Product Purpose

**Sync** (SAMSync 2.0 until December 2026) replaces the legacy Microsoft Power Platform workspace with a unified, internal-only Softcat web application and PostgreSQL-ready C#/.NET + React architecture. Success means SAM staff can open the app and immediately triage HOT escalations, expiring renewals, red/amber hosted servers, and active support cases—then drill directly into full-page editable workspaces with zero Power Apps delegation limits, zero broken Dataverse roles, and full enterprise security audit readiness.

## Positioning

Purpose-built for Softcat's Software Asset Management (SAM) delivery lifecycle—unifying Customer CRM, Product-to-Renewal license allocation, Consultancy Delivery, modular Healthcheck/Buildsheet authoring, and Hosted Server Telemetry into one cohesive internal operations cockpit maintained by two primary developers.

## Operating Context

- Internal Softcat work infrastructure only (no public internet exposure; Microsoft Entra ID OIDC/SAML target authentication).
- Daily workflow begins at the **Daily SAM Triage Cockpit** (`Home`), followed by direct full-page editing of Accounts, Renewals/Products, Consultancy Projects, Documents, and Support Cases.
- Must satisfy Softcat security, UK GDPR, ITIL CAB change control, and WCAG 2.1 AA internal accessibility standards.

## Capabilities and Constraints

- **5 Least-Privilege Roles:** `Admin`, `Consultant`, `Support`, `CJT`, `ReadOnly` (with server-side policy parity).
- **Direct Full-Page Editing:** Sticky command bar (`Discard` / `Save` / `Ctrl+S`) on Account, Consultancy, Document, and Case workspaces.
- **Renewals-to-Products Allocation:** Each renewal record tracks contract dates, billing schedule, license counts, notice status, and applicable customer products.
- **Dynamic Document Modules:** Toggling assessment sections dynamically reveals/hides dedicated tabs (Sign-Off, Customer Overview, Advice, Snow Servers, SMACC, Atlas, Currency, Connectors, Users, Snow Agents).
- **Current Baseline Scope:** Core UI, local browser persistence (`SamSyncDataContext`), and C#/.NET 8 API skeleton; external third-party API connectors (ServiceNow, M365, Flexera) and background automation workers are intentionally deferred.

## Brand Commitments

- **Softcat Purple Brand Anchor:** Maintain Softcat Purple as the primary brand identity across both Light and Dark themes, executed as a crisp, restrained, high-clarity enterprise operations cockpit.

## Evidence on Hand

- Seeded internal sample dataset (`frontend/src/data/mockData.ts`) covering representative Accounts, Contacts, Products, Renewals, Consultancy Projects/Tasks, Healthcheck/Buildsheet Documents, Hosted Servers, Support Cases, ServiceNow Mappings, and Timeline Notes/Attachments.

## Product Principles

1. **Triage First, Drill Deep Second:** Surface urgent operational exceptions (HOT accounts, expiring renewals, server alerts, open cases) on opening without forcing multi-hop navigation.
2. **Earn Every Pixel:** Remove developer/migration scaffolding from user-facing chrome; use plain Softcat SAM operational terminology.
3. **Keyboard-First & Accessible:** Every record link, accordion, dialog, save action, and quick-jump path works cleanly via keyboard (`Ctrl+K`, `Ctrl+S`, `Ctrl+Enter`, `Esc`, `:focus-visible`).
4. **Safe Self-Service:** Less-technical admins can edit page announcements and custom HTML blocks in-browser with automatic script sanitization.

## Accessibility & Inclusion

- Target **WCAG 2.1 AA** compliance across both Light and Dark themes (≥4.5:1 body text contrast, full keyboard operability, semantic landmarks/dialogs, screen-reader labels on status and icon controls).
