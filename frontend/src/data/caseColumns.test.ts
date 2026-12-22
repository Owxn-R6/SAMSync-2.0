import { describe, expect, it } from "vitest";
import { SupportCase } from "../types";
import {
  caseCategory,
  caseListColumns,
  casePriorityRank,
  casePriorityTone,
  findVendorCase,
  vendorRefParts,
  vendorRefsIn,
} from "./caseColumns";

const c = (id: string, caseNumber: string, isVendorCase: boolean) =>
  ({ id, caseNumber, isVendorCase }) as SupportCase;

describe("findVendorCase", () => {
  const cases = [
    c("sn", "05137938", false),
    c("flex", "05137938", true),
    c("other", "05140127", true),
  ];

  it("finds the vendor case with that number, never a non-vendor case", () => {
    expect(findVendorCase(cases, "05137938")?.id).toBe("flex");
  });

  it("finds nothing for an unknown or empty reference", () => {
    expect(findVendorCase(cases, "99999999")).toBeUndefined();
    expect(findVendorCase(cases, "")).toBeUndefined();
  });
});

describe("vendorRefsIn", () => {
  it("finds every reference, however the second one was added (real examples)", () => {
    expect(vendorRefsIn("03004995 / 03041804")).toEqual([
      "03004995",
      "03041804",
    ]);
    expect(vendorRefsIn("05032140/05037927")).toEqual(["05032140", "05037927"]);
    expect(vendorRefsIn("04337124/ New one- 04970041")).toEqual([
      "04337124",
      "04970041",
    ]);
    expect(vendorRefsIn("04797663 - NEW 02971515")).toEqual([
      "04797663",
      "02971515",
    ]);
    expect(vendorRefsIn("03050610 Same as NBS issue SCCS0024413")).toEqual([
      "03050610",
      "SCCS0024413",
    ]);
    expect(vendorRefsIn("05137938, 05137938")).toEqual(["05137938"]);
  });

  it("finds nothing in an empty field or plain text", () => {
    expect(vendorRefsIn("")).toEqual([]);
    expect(vendorRefsIn(undefined)).toEqual([]);
    expect(vendorRefsIn("Raised by phone")).toEqual([]);
  });
});

describe("vendorRefParts", () => {
  it("keeps the text around the references", () => {
    expect(vendorRefParts("04337124/ New one- 04970041")).toEqual([
      { text: "04337124", isRef: true },
      { text: "/ New one- ", isRef: false },
      { text: "04970041", isRef: true },
    ]);
  });
});

describe("caseCategory", () => {
  it("shows the category and subcategory together, or nothing", () => {
    expect(
      caseCategory({
        category: "User access",
        subcategory: "SSO or certificate",
      } as SupportCase),
    ).toBe("User access > SSO or certificate");
    expect(caseCategory({ category: "", subcategory: "" } as SupportCase)).toBe(
      "",
    );
  });
});

describe("casePriorityRank", () => {
  it("reads SAMSync and ServiceNow priority labels", () => {
    expect(casePriorityRank("P1")).toBe(1);
    expect(casePriorityRank("1 - Critical")).toBe(1);
    expect(casePriorityRank("2 - High")).toBe(2);
    expect(casePriorityRank("p3")).toBe(3);
    expect(casePriorityRank("Low")).toBe(4);
    expect(casePriorityRank("12")).toBe(9);
    expect(casePriorityRank("")).toBe(9);
    expect(casePriorityRank(undefined)).toBe(9);
  });

  it("colours 1 red, 2 amber and the rest grey", () => {
    expect(casePriorityTone("1 - Critical")).toBe("red");
    expect(casePriorityTone("P2")).toBe("amber");
    expect(casePriorityTone("4 - Low")).toBe("gray");
  });
});

describe("caseListColumns", () => {
  it("has a Category header, so the Cases page cells line up with their headers", () => {
    expect(caseListColumns.map((col) => col.label)).toContain("Category");
  });
});
