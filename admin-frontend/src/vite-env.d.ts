/// <reference types="vite/client" />

declare module 'virtual:db-scripts' {
  const scripts: { file: string; summary: string }[];
  export default scripts;
}
