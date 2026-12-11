import { createRouter, createWebHistory } from 'vue-router';
import { useAuthStore } from '@/stores/auth.store';

import DefaultLayout from '@/layouts/DefaultLayout.vue';
import PublicLayout from '@/layouts/PublicLayout.vue';

const routes = [
  // Public routes for Anonymous viewers / Guests & OAuth consent legal pages
  {
    path: '/public',
    component: PublicLayout,
    children: [
      {
        path: '',
        redirect: '/public/calendar',
      },
      {
        path: 'calendar',
        name: 'PublicCalendar',
        component: () => import('@/views/PublicCalendarView.vue'),
        meta: {
          title: 'Lịch Làm Việc & Hẹn Lịch Công Khai',
          description: 'Khung giờ làm việc bận/rảnh công khai được đồng bộ tự động từ Google Calendar. Đăng ký và kết nối lịch hẹn nhanh chóng.',
          isPublic: true,
        },
      },
    ],
  },

  {
    path: '/privacy',
    component: PublicLayout,
    children: [
      {
        path: '',
        name: 'PrivacyPolicy',
        component: () => import('@/views/PrivacyPolicyView.vue'),
        meta: {
          title: 'Chính sách Bảo mật',
          description: 'Chính sách bảo mật dữ liệu Google Workspace và AI của G-Ops Hub.',
          isPublic: true,
        },
      },
    ],
  },
  {
    path: '/policy',
    redirect: '/privacy',
  },
  {
    path: '/terms',
    component: PublicLayout,
    children: [
      {
        path: '',
        name: 'TermsOfService',
        component: () => import('@/views/TermsOfServiceView.vue'),
        meta: {
          title: 'Điều khoản Sử dụng',
          description: 'Điều khoản sử dụng cổng điều hành và lịch công khai G-Ops Hub.',
          isPublic: true,
        },
      },
    ],
  },

  // Auth & Guest Landing
  {
    path: '/login',
    name: 'Login',
    component: () => import('@/views/LoginView.vue'),
    meta: {
      title: 'Cổng Điều Hành & Đăng Nhập',
      description: 'G-Ops Hub — Nền tảng điều hành và tự động hóa tác vụ Google Workspace toàn diện tích hợp Gemini AI và Hangfire.',
      isPublic: true,
    },
  },

  // Protected Admin routes (SEO: Strictly noindex, nofollow)
  {
    path: '/',
    component: DefaultLayout,
    meta: { requiresAuth: true, isPublic: false },
    children: [
      {
        path: '',
        redirect: '/dashboard',
      },
      {
        path: 'dashboard',
        name: 'Dashboard',
        component: () => import('@/views/DashboardView.vue'),
        meta: { title: 'Bảng Điều Khiển' },
      },
      {
        path: 'email',
        name: 'EmailOps',
        component: () => import('@/views/EmailOpsView.vue'),
        meta: { title: 'Email Ops & Dọn Dẹp AI', tab: 'inbox' },
      },
      {
        path: 'email/inbox',
        redirect: '/email',
      },
      {
        path: 'email/reviews',
        name: 'EmailOpsReviews',
        component: () => import('@/views/EmailOpsView.vue'),
        meta: { title: 'Email Chờ Duyệt Dọn Dẹp', tab: 'reviews' },
      },
      {
        path: 'email/drafts',
        name: 'EmailOpsDrafts',
        component: () => import('@/views/EmailOpsView.vue'),
        meta: { title: 'Bản Nháp AI Chờ Duyệt', tab: 'drafts' },
      },
      {
        path: 'email/rules',
        name: 'EmailOpsRules',
        component: () => import('@/views/EmailOpsView.vue'),
        meta: { title: 'Quy Tắc Dọn Dẹp Email', tab: 'rules' },
      },
      {
        path: 'email/logs',
        name: 'EmailOpsLogs',
        component: () => import('@/views/EmailOpsView.vue'),
        meta: { title: 'Nhật Ký Dọn Dẹp Email', tab: 'logs' },
      },
      {
        path: 'calendar',
        name: 'Calendar',
        component: () => import('@/views/CalendarView.vue'),
        meta: { title: 'Lịch Làm Việc Admin', tab: 'calendar' },
      },
      {
        path: 'calendar/extracted',
        name: 'CalendarExtracted',
        component: () => import('@/views/CalendarView.vue'),
        meta: { title: 'Lịch Hẹn Trích Xuất AI', tab: 'extracted' },
      },
      {
        path: 'finance',
        name: 'Finance',
        component: () => import('@/views/FinanceView.vue'),
        meta: { title: 'Biến Động Số Dư & Tài Chính' },
      },
      {
        path: 'tasks',
        name: 'Tasks',
        component: () => import('@/views/TasksView.vue'),
        meta: { title: 'Quản Lý Công Việc' },
      },
      {
        path: 'drive-guard',
        name: 'DriveGuard',
        component: () => import('@/views/DriveGuardView.vue'),
        meta: { title: 'DriveGuard Bảo Mật' },
      },
      {
        path: 'background-jobs',
        name: 'BackgroundJobs',
        component: () => import('@/views/BackgroundJobsView.vue'),
        meta: { title: 'Tác Vụ Chạy Ngầm & Giám Sát', tab: 'upcoming' },
      },
      {
        path: 'background-jobs/history',
        name: 'BackgroundJobsHistory',
        component: () => import('@/views/BackgroundJobsView.vue'),
        meta: { title: 'Lịch Sử Tác Vụ Chạy Ngầm', tab: 'history' },
      },
      {
        path: 'settings',
        name: 'Settings',
        component: () => import('@/views/SettingsView.vue'),
        meta: { title: 'Cấu Hình Hệ Thống', tab: 'jobs' },
      },
      {
        path: 'settings/jobs',
        redirect: '/settings',
      },
      {
        path: 'settings/alerts',
        name: 'SettingsAlerts',
        component: () => import('@/views/SettingsView.vue'),
        meta: { title: 'Cấu Hình Kênh Thông Báo', tab: 'alerts' },
      },
      {
        path: 'settings/ai',
        name: 'SettingsAi',
        component: () => import('@/views/SettingsView.vue'),
        meta: { title: 'Cấu Hình AI & Quota Gemini', tab: 'ai' },
      },
      {
        path: 'settings/storage',
        name: 'SettingsStorage',
        component: () => import('@/views/SettingsView.vue'),
        meta: { title: 'Cấu Hình Lưu Trữ & Whitelist', tab: 'storage' },
      },
    ],
  },

  // Fallback
  {
    path: '/:pathMatch(.*)*',
    redirect: '/login',
  },
];

const router = createRouter({
  history: createWebHistory(),
  routes,
  scrollBehavior(_to, _from, savedPosition) {
    if (savedPosition) {
      return savedPosition;
    } else {
      return { top: 0 };
    }
  },
});

router.beforeEach(async (to) => {
  const authStore = useAuthStore();
  
  if (authStore.token && !authStore.user) {
    await authStore.fetchCurrentUser();
  }

  if (to.meta.requiresAuth && !authStore.isAuthenticated) {
    return { name: 'Login' };
  }
  return true;
});

router.afterEach((to) => {
  // 1. Dynamic Document Title
  const baseTitle = 'G-Ops Hub';
  if (to.meta.title) {
    document.title = `${to.meta.title} — ${baseTitle}`;
  } else {
    document.title = `${baseTitle} — Google Workspace AI Assistant`;
  }

  // 2. Strict SEO Robots Meta Handling
  // Guest surfaces get indexed; protected authenticated views are strictly noindexed
  let robotsMeta = document.querySelector('meta[name="robots"]') as HTMLMetaElement | null;
  if (!robotsMeta) {
    robotsMeta = document.createElement('meta');
    robotsMeta.name = 'robots';
    document.head.appendChild(robotsMeta);
  }

  const isGuestRoute = to.meta.isPublic === true;
  if (isGuestRoute) {
    robotsMeta.content = 'index, follow';
  } else {
    robotsMeta.content = 'noindex, nofollow, noarchive';
  }

  // 3. Dynamic Canonical, Open Graph & Meta Description for public SEO/GEO surfaces
  const canonicalUrl = `https://gwpa.thienhn.io.vn${to.path}`;
  let canonicalLink = document.querySelector('link[rel="canonical"]') as HTMLLinkElement | null;
  if (isGuestRoute) {
    if (!canonicalLink) {
      canonicalLink = document.createElement('link');
      canonicalLink.rel = 'canonical';
      document.head.appendChild(canonicalLink);
    }
    canonicalLink.href = canonicalUrl;
  } else if (canonicalLink) {
    canonicalLink.remove();
  }

  const pageTitle = document.title;
  const setMeta = (selector: string, content: string) => {
    const el = document.querySelector(selector) as HTMLMetaElement | null;
    if (el) el.content = content;
  };
  if (isGuestRoute) {
    setMeta('meta[property="og:url"]', canonicalUrl);
    setMeta('meta[property="twitter:url"]', canonicalUrl);
    setMeta('meta[property="og:title"]', pageTitle);
    setMeta('meta[property="twitter:title"]', pageTitle);
  }

  if (to.meta.description) {
    const descContent = to.meta.description as string;
    setMeta('meta[name="description"]', descContent);
    setMeta('meta[property="og:description"]', descContent);
    setMeta('meta[property="twitter:description"]', descContent);
  }
});

export default router;
