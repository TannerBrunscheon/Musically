import { createMemoryHistory, createRouter } from 'vue-router';
import { routes } from '@/router';

export function createTestRouter(initialPath = '/') {
  const testRouter = createRouter({
    history: createMemoryHistory(),
    routes,
  });
  void testRouter.push(initialPath);
  return testRouter;
}
