import { mkdir, readFile, readdir, writeFile, copyFile } from "node:fs/promises";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { minify } from "terser";

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const outputDirectory = process.argv[2] ? path.resolve(process.argv[2]) : null;

if (!outputDirectory) {
  throw new Error("Usage: npm run build:release-assets -- <output-web-directory>");
}

if (outputDirectory === repositoryRoot || outputDirectory === path.join(repositoryRoot, "js")) {
  throw new Error("The release output must not replace source files.");
}

await mkdir(outputDirectory, { recursive: true });

for (const fileName of ["index.html", "style.css"]) {
  await copyFile(path.join(repositoryRoot, fileName), path.join(outputDirectory, fileName));
}

async function processDirectory(sourceDirectory, destinationDirectory) {
  await mkdir(destinationDirectory, { recursive: true });
  const entries = await readdir(sourceDirectory, { withFileTypes: true });

  for (const entry of entries) {
    const sourcePath = path.join(sourceDirectory, entry.name);
    const destinationPath = path.join(destinationDirectory, entry.name);

    if (entry.isDirectory()) {
      await processDirectory(sourcePath, destinationPath);
      continue;
    }

    if (!entry.isFile()) {
      continue;
    }

    if (path.extname(entry.name).toLowerCase() === ".js") {
      await minifyFile(sourcePath, destinationPath);
    } else {
      await copyFile(sourcePath, destinationPath);
    }
  }
}

async function minifyFile(sourcePath, destinationPath) {
  const source = await readFile(sourcePath, "utf8");
  const result = await minify(source, {
    compress: true,
    mangle: true,
    format: { comments: false },
  });

  if (typeof result.code !== "string") {
    throw new Error(`Terser did not produce output for ${path.relative(repositoryRoot, sourcePath)}.`);
  }

  await writeFile(destinationPath, `${result.code}\n`, "utf8");
}

await minifyFile(path.join(repositoryRoot, "script.js"), path.join(outputDirectory, "script.js"));
await processDirectory(path.join(repositoryRoot, "js"), path.join(outputDirectory, "js"));
