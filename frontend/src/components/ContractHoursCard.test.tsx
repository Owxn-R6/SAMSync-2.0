import { act } from "react";
import { createRoot } from "react-dom/client";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ContractHoursData } from "./ContractHoursCard";

(
  globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }
).IS_REACT_ACT_ENVIRONMENT = true;

const data = (over: Partial<ContractHoursData> = {}): ContractHoursData => ({
  canEnter: true,
  canManage: false,
  contract: { hoursPerPeriod: 40, periodMonths: 3, periodStart: "2026-10-01" },
  balance: {
    periodStart: "2026-10-01",
    periodEnd: "2027-01-01",
    hours: 40,
    used: 34,
    remaining: 6,
    remainingPercent: 15,
  },
  burndown: [
    { date: "2026-10-01", remaining: 40 },
    { date: "2026-11-02", remaining: 6 },
  ],
  entries: [
    {
      id: "e1",
      date: "2026-11-02",
      hours: 30,
      note: "Workshop",
      userName: "Connie",
      projectId: "p1",
      projectName: "Healthcheck",
      taskId: null,
      taskName: null,
      canEdit: true,
    },
    {
      id: "e2",
      date: "2026-10-05",
      hours: 4,
      note: null,
      userName: "Otto",
      canEdit: false,
    },
  ],
  projects: [
    { id: "p1", name: "Healthcheck", estimatedHours: 10, loggedHours: 30 },
  ],
  tasks: [],
  ...over,
});
let answer = data();
const apiJson = vi.fn<(...args: unknown[]) => Promise<ContractHoursData>>(
  async () => answer,
);
vi.mock("../api/client", () => ({
  apiJson: (...args: unknown[]) => apiJson(...args),
}));
let role = "Consultant";
vi.mock("../auth/RoleContext", () => ({
  useRole: () => ({ role, can: () => true }),
}));
vi.mock("../context/ToastContext", () => ({
  useToast: () => ({ showToast: () => undefined }),
}));

const { ContractHoursCard } = await import("./ContractHoursCard");

async function render() {
  const container = document.createElement("div");
  const root = createRoot(container);
  await act(async () => root.render(<ContractHoursCard accountId="a1" />));
  return { container, root };
}

function type(input: HTMLInputElement, value: string) {
  act(() => {
    Object.getOwnPropertyDescriptor(
      HTMLInputElement.prototype,
      "value",
    )!.set!.call(input, value);
    input.dispatchEvent(new Event("input", { bubbles: true }));
  });
}

describe("ContractHoursCard (issue #552)", () => {
  beforeEach(() => {
    role = "Consultant";
    answer = data();
    apiJson.mockClear();
  });

  it("shows the balance with a burn-down, and only offers changes on entries the person may change", async () => {
    const { container, root } = await render();
    expect(apiJson).toHaveBeenCalledWith("/contract-hours/a1", "Consultant");
    expect(container.textContent).toContain("6 of 40 hours left");
    expect(container.querySelector(".badge-amber")?.textContent).toBe(
      "15% left",
    );
    expect(
      container.querySelector('svg[role="img"]')?.getAttribute("aria-label"),
    ).toContain("period ends 31 Dec 2026");
    expect(container.textContent).toContain(
      "Healthcheck: 30 of 10 estimated hours logged",
    );
    expect(
      container.querySelectorAll('button[aria-label^="Edit"]'),
    ).toHaveLength(1);
    expect(container.textContent).not.toContain("Set contract hours");
    act(() => root.unmount());
  });

  it("adds time", async () => {
    const { container, root } = await render();
    type(container.querySelector<HTMLInputElement>("#time-hours")!, "1.5");
    type(container.querySelector<HTMLInputElement>("#time-note")!, "Call");
    await act(async () =>
      container
        .querySelector<HTMLFormElement>("#time-hours")!
        .form!.dispatchEvent(
          new Event("submit", { bubbles: true, cancelable: true }),
        ),
    );
    expect(apiJson).toHaveBeenLastCalledWith(
      "/contract-hours/a1/entries",
      "Consultant",
      {
        method: "POST",
        body: expect.objectContaining({
          hours: 1.5,
          note: "Call",
          projectId: null,
          taskId: null,
        }),
      },
    );
    act(() => root.unmount());
  });

  it("keeps removing from CJT, and lets a Lead set the contract", async () => {
    role = "CJT";
    const cjt = await render();
    expect(
      cjt.container.querySelectorAll('button[aria-label^="Remove"]'),
    ).toHaveLength(0);
    act(() => cjt.root.unmount());

    role = "Lead";
    answer = data({
      canManage: true,
      contract: null,
      balance: null,
      burndown: [],
    });
    const { container, root } = await render();
    expect(container.textContent).toContain("No contracted hours set");
    const open = [...container.querySelectorAll("button")].find(
      (b) => b.textContent === "Set contract hours",
    )!;
    await act(async () => open.click());
    type(container.querySelector<HTMLInputElement>("#contract-hours")!, "100");
    await act(async () =>
      container
        .querySelector<HTMLFormElement>("#contract-hours")!
        .form!.dispatchEvent(
          new Event("submit", { bubbles: true, cancelable: true }),
        ),
    );
    expect(apiJson).toHaveBeenLastCalledWith(
      "/contract-hours/a1/contract",
      "Lead",
      {
        method: "PUT",
        body: expect.objectContaining({
          hoursPerPeriod: 100,
          periodMonths: 12,
        }),
      },
    );
    act(() => root.unmount());
  });
});
