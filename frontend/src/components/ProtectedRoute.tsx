"use client";

import { useEffect, useSyncExternalStore, type ReactNode } from "react";
import { useRouter } from "next/navigation";

type ProtectedRouteProps = {
  children: ReactNode;
};

const subscribe = (onChange: () => void) => {
  window.addEventListener("storage", onChange);
  return () => window.removeEventListener("storage", onChange);
};

/**
 * Client-side guard. The token lives in localStorage, which the server cannot read, so the server
 * snapshot is "unknown" (undefined) and nothing renders until the browser has checked.
 */
export default function ProtectedRoute({ children }: ProtectedRouteProps) {
  const router = useRouter();
  const token = useSyncExternalStore(subscribe, () => localStorage.getItem("token"), () => undefined);

  useEffect(() => {
    if (token === null) router.replace("/login");
  }, [token, router]);

  return token ? children : null;
}
