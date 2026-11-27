// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { Providers, fakeClient, stubDialogs } from "../../test-support.tsx";
import { AccountPage } from "./account.tsx";
import { conduitMessages } from "./index.ts";

afterEach(cleanup);
stubDialogs();

const account = {
  id: "r1",
  username: "Sample username",
  email: "Sample email",
  bio: "Sample bio",
  image: "Sample image",
  version: "v1",
  createdAt: "2026-11-26T10:00:00Z",
  updatedAt: "2026-11-26T10:00:00Z",
};
const moderator = ["Conduit.Accounts.Read", "Conduit.Accounts.Update", "Conduit.Accounts.SetModerator"];
const list = (items: readonly unknown[]) => () => ({ items, nextCursor: null });

function page(client: ReturnType<typeof fakeClient>["client"], permissions: readonly string[]) {
  render(
    <Providers client={client} permissions={permissions} messages={conduitMessages.en}>
      <AccountPage />
    </Providers>,
  );
}

describe("the Account screens", () => {
  it("lists the accounts", async () => {
    const { client } = fakeClient({ "GET /api/v1/accounts": list([account]) });
    page(client, moderator);
    expect(await screen.findByText("Sample username")).toBeTruthy();
  });

  it("changes an account with If-Match and sends only the field that changed", async () => {
    const { client, calls } = fakeClient({
      "GET /api/v1/accounts": list([account]),
      "GET /api/v1/accounts/{accountId}": () => account,
      "PATCH /api/v1/accounts/{accountId}": () => ({ ...account, username: "Edited", version: "v2" }),
    });
    page(client, moderator);
    fireEvent.click(await screen.findByRole("link", { name: "Sample username" }));
    const text = await screen.findByLabelText(/^Username/);
    fireEvent.change(text, { target: { value: "Edited" } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    await waitFor(() => {
      expect(calls.some((c) => c.method === "PATCH")).toBe(true);
    });
    const patch = calls.find((c) => c.method === "PATCH")?.options as { body: Record<string, unknown>; headers: Record<string, string> };
    expect(patch.body).toEqual({ username: "Edited" });
    expect(patch.headers["If-Match"]).toBe('"v1"');
  });

  it("offers no create button, not even to a moderator: accounts are made by registration only", async () => {
    const { client } = fakeClient({ "GET /api/v1/accounts": list([account]) });
    page(client, moderator);
    expect(await screen.findByText("Sample username")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "New account" })).toBeNull();
  });
});
