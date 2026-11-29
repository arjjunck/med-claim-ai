import { Module } from "@nestjs/common";
import { PostgresAuditSink } from "../agent/audit.js";
import { NvidiaLlmClient } from "../agent/llm.js";
import { loadConfig, type Config } from "../config.js";
import { Database } from "../db.js";
import { AgentController, HealthController } from "./agent.controller.js";
import { AuthGuard } from "./auth.guard.js";
import { AUDIT, CONFIG, DATABASE, LLM } from "./tokens.js";

@Module({
  controllers: [AgentController, HealthController],
  providers: [
    AuthGuard,
    { provide: CONFIG, useFactory: loadConfig },
    { provide: DATABASE, useFactory: (config: Config) => Database.connect(config.databaseUrl), inject: [CONFIG] },
    { provide: LLM, useFactory: (config: Config) => new NvidiaLlmClient(config.nvidiaApiKey, config.model, config.chatUrl), inject: [CONFIG] },
    { provide: AUDIT, useFactory: (db: Database) => new PostgresAuditSink(db), inject: [DATABASE] },
  ],
})
export class AppModule {}
