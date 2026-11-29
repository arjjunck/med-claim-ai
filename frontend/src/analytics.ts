"use client";

import posthog from "posthog-js";
import * as Sentry from "@sentry/react";

/**
 * Product analytics (PostHog) and error monitoring (Sentry) for the browser. Both are off unless their
 * keys are set at build time (NEXT_PUBLIC_POSTHOG_KEY, NEXT_PUBLIC_SENTRY_DSN). Events carry ids, counts
 * and verdicts only: never question text, answers or claim details.
 */
let started = false;

export function startMonitoring() {
  if (started || typeof window === "undefined") return;
  started = true;

  const sentryDsn = process.env.NEXT_PUBLIC_SENTRY_DSN;
  // The browser SDK sends no IP or cookies unless configured to; nothing extra is enabled here.
  if (sentryDsn) Sentry.init({ dsn: sentryDsn, tracesSampleRate: 0.1 });

  const posthogKey = process.env.NEXT_PUBLIC_POSTHOG_KEY;
  if (posthogKey)
    posthog.init(posthogKey, {
      api_host: process.env.NEXT_PUBLIC_POSTHOG_HOST ?? "https://eu.i.posthog.com",
      autocapture: false,
      capture_pageview: true,
      persistence: "localStorage",
    });
}

type Events = {
  question_asked: { sources: number; abstained: boolean };
  answer_feedback: { rating: "up" | "down" };
  agent_review_run: { verdict: string; steps: number; fail_safe: boolean };
  agent_decision: { decision: "accepted" | "overridden"; verdict: string };
};

export function track<E extends keyof Events>(event: E, properties: Events[E]) {
  if (process.env.NEXT_PUBLIC_POSTHOG_KEY) posthog.capture(event, properties);
}
