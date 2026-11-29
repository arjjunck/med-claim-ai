"use client";

import dynamic from "next/dynamic";
import type { ComponentType } from "react";
import ProtectedRoute from "./ProtectedRoute";

/**
 * The views were written as a single-page app: they read localStorage (the JWT) while rendering, which
 * does not exist on the server. They are therefore rendered in the browser only (ssr: false), which keeps
 * their behaviour identical to the Vite app. Protected views get the same login redirect as before.
 */
export function clientPage(load: () => Promise<{ default: ComponentType }>, options: { protect?: boolean } = {}) {
  const View = dynamic(load, { ssr: false });
  return function Page() {
    return options.protect ? (
      <ProtectedRoute>
        <View />
      </ProtectedRoute>
    ) : (
      <View />
    );
  };
}
