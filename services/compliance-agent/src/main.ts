import "reflect-metadata";
import { NestFactory } from "@nestjs/core";
import { DocumentBuilder, SwaggerModule } from "@nestjs/swagger";
import { AppModule } from "./nest/app.module.js";

async function bootstrap() {
  const app = await NestFactory.create(AppModule);
  app.enableShutdownHooks();

  const document = SwaggerModule.createDocument(app, new DocumentBuilder()
    .setTitle("MediClaim compliance agent")
    .setDescription("Reviews claims against the policy with a tool-calling agent. The agent can flag a claim or report no issues; it can never approve one.")
    .setVersion("0.1.0")
    .addBearerAuth()
    .build());
  SwaggerModule.setup("agent/docs", app, document, { jsonDocumentUrl: "agent/openapi.json" });

  const port = Number(process.env.PORT ?? 3001);
  await app.listen(port);
  console.log(`Compliance agent listening on ${port} (OpenAPI at /agent/docs)`);
}

void bootstrap();
