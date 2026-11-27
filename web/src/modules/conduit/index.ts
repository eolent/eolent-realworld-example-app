// The frontend module of Conduit: its routes, menu entries and "+ Create" entries, and its texts. `eolent entity add --ui` adds an entity at the marked lines; the rest is yours.
import type { ComponentType } from "react";
import type { ModuleRegistration } from "@eolent/core";
import { AccountPage } from "./account.tsx";
import { accountMessages } from "./account.messages.ts";
import { ArticlePage } from "./article.tsx";
import { articleMessages } from "./article.messages.ts";
import { CommentPage } from "./comment.tsx";
import { commentMessages } from "./comment.messages.ts";
// eolent:imports

/** Register it with `registry.register(conduitModule())` and `catalog.register("conduit", conduitMessages)` (src/modules/index.ts does). */
export function conduitModule(): ModuleRegistration<ComponentType> {
  return {
    name: "Conduit",
    routes: [
      { id: "conduit.accounts", path: "/accounts", component: AccountPage, permission: "Conduit.Accounts.Read" },
      { id: "conduit.accounts.record", path: "/accounts/:id", component: AccountPage, permission: "Conduit.Accounts.Read" },
      { id: "conduit.articles", path: "/articles", component: ArticlePage, permission: "Conduit.Articles.Read" },
      { id: "conduit.articles.record", path: "/articles/:id", component: ArticlePage, permission: "Conduit.Articles.Read" },
      { id: "conduit.comments", path: "/comments", component: CommentPage, permission: "Conduit.Comments.Read" },
      { id: "conduit.comments.record", path: "/comments/:id", component: CommentPage, permission: "Conduit.Comments.Read" },
      // eolent:routes
    ],
    menu: [
      { id: "conduit.menu.accounts", label: "conduit.account.menu", route: "conduit.accounts", permission: "Conduit.Accounts.Read" },
      { id: "conduit.menu.articles", label: "conduit.article.menu", route: "conduit.articles", permission: "Conduit.Articles.Read" },
      { id: "conduit.menu.comments", label: "conduit.comment.menu", route: "conduit.comments", permission: "Conduit.Comments.Read" },
      // eolent:menu
    ],
    create: [
      { id: "conduit.create.articles", label: "conduit.article.new", route: "conduit.articles", permission: "Conduit.Articles.Create" },
      { id: "conduit.create.comments", label: "conduit.comment.new", route: "conduit.comments", permission: "Conduit.Comments.Create" },
      // eolent:create
    ],
  };
}

export const conduitMessages = {
  en: {
    ...accountMessages.en,
    ...articleMessages.en,
    ...commentMessages.en,
    // eolent:messages-en
  },
  cs: {
    ...accountMessages.cs,
    ...articleMessages.cs,
    ...commentMessages.cs,
    // eolent:messages-cs
  },
};
