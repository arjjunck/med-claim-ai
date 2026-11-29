"use client";

import { useEffect } from "react";
import { startMonitoring } from "../analytics";

export default function Monitoring() {
  useEffect(() => startMonitoring(), []);
  return null;
}
