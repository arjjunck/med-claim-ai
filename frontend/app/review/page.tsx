"use client";

import { clientPage } from "@/components/ClientPage";

export default clientPage(() => import("@/views/ClaimReviewPage"), { protect: true });
