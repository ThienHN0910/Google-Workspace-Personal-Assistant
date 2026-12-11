<template>
  <article class="legal-page">
    <header class="legal-header">
      <div class="legal-eyebrow">
        <i class="pi pi-file"></i>
        <span>TERMS OF SERVICE • PERSONAL WORKSPACE OPERATIONS</span>
      </div>
      <h1>Điều khoản Sử dụng (Terms of Service)</h1>
      <p class="legal-lead">
        Điều khoản này quy định phạm vi sử dụng cổng điều hành G-Ops Hub tại <code>https://gwpa.thienhn.io.vn</code>
        và cổng lịch công khai dành cho khách ghé thăm.
      </p>
      <div class="legal-meta">
        <span><i class="pi pi-calendar"></i> Cập nhật: 12/12/2026</span>
        <span><i class="pi pi-user"></i> Chủ sở hữu: ThienHN (<a href="mailto:hnt.vn.vn@gmail.com">hnt.vn.vn@gmail.com</a>)</span>
      </div>
    </header>

    <section class="legal-card">
      <h2><i class="pi pi-compass"></i> 1. Mục đích hệ thống</h2>
      <p>
        G-Ops Hub là công cụ tự động hóa tác vụ cá nhân (dọn dẹp hộp thư, trích xuất lịch hẹn, ghi nhận giao dịch ngân hàng từ email, giám sát Google Drive và đồng bộ Google Tasks).
        Cổng quản trị chỉ dành cho chủ sở hữu được cấp quyền; khách vãng lai chỉ được xem khung giờ Bận/Rảnh công khai tại <router-link to="/public/calendar">/public/calendar</router-link>.
      </p>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-sliders-h"></i> 2. Cơ chế an toàn &amp; Kiểm soát của người dùng</h2>
      <ul>
        <li>
          <strong>Human-in-the-loop:</strong> Bản nháp trả lời AI, lịch hẹn trích xuất từ email, và quy tắc dọn thư mới đều đi qua bước chờ duyệt trước khi thực thi tự động.
        </li>
        <li>
          <strong>Bảo vệ dữ liệu Gmail &amp; Drive:</strong> Thư bị dọn chỉ được chuyển vào Thùng rác (lưu giữ 30 ngày theo chính sách Gmail), không xóa vĩnh viễn; tệp Drive nghi vấn được chuyển vào thư mục cách ly và có thể khôi phục.
        </li>
        <li>
          <strong>Miền tài chính &amp; ngân hàng:</strong> Giao dịch chỉ đọc từ email thông báo, không thực hiện bất kỳ thao tác chuyển tiền hay đăng nhập ngân hàng nào.
        </li>
      </ul>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-exclamation-circle"></i> 3. Giới hạn trách nhiệm</h2>
      <p>
        Hệ thống vận hành theo nguyên trạng ("as-is") trên hạ tầng miễn phí (Vercel, MonsterASP, MongoDB Atlas M0, Google Gemini Free Tier).
        Các phân tích AI mang tính hỗ trợ; người dùng chịu trách nhiệm kiểm tra và phê duyệt đối với các quyết định quan trọng (lịch hẹn, giao dịch, quy tắc dọn thư).
      </p>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-envelope"></i> 4. Liên hệ &amp; Thay đổi điều khoản</h2>
      <p>
        Mọi thắc mắc về điều khoản hoặc quyền truy cập vui lòng liên hệ <a href="mailto:hnt.vn.vn@gmail.com">hnt.vn.vn@gmail.com</a>.
        Thông tin chi tiết về xử lý dữ liệu xem tại <router-link to="/privacy">Chính sách Bảo mật</router-link>.
      </p>
    </section>
  </article>
</template>

<script setup lang="ts">
// Public terms of service page for Google OAuth consent screen compliance.
</script>

<style scoped lang="scss">
.legal-page {
  max-width: 880px;
  margin: 0 auto;
  display: flex;
  flex-direction: column;
  gap: 1.25rem;
}

.legal-header {
  padding: 1.5rem 0 0.5rem;
  border-bottom: 1px solid rgba(148, 163, 184, 0.14);

  .legal-eyebrow {
    display: inline-flex;
    align-items: center;
    gap: 0.45rem;
    font-size: 0.72rem;
    font-weight: 700;
    letter-spacing: 0.06em;
    color: #38bdf8;
    background: rgba(6, 182, 212, 0.12);
    border: 1px solid rgba(6, 182, 212, 0.3);
    padding: 0.25rem 0.7rem;
    border-radius: 9999px;
    margin-bottom: 0.85rem;
  }

  h1 {
    margin: 0 0 0.65rem;
    font-size: clamp(1.6rem, 3vw, 2.1rem);
    font-weight: 800;
    color: #f8fafc;
    letter-spacing: -0.02em;
  }

  .legal-lead {
    margin: 0 0 1rem;
    font-size: 0.95rem;
    line-height: 1.65;
    color: #94a3b8;

    code {
      background: rgba(99, 102, 241, 0.14);
      color: #c7d2fe;
      padding: 0.1rem 0.35rem;
      border-radius: 0.3rem;
      font-size: 0.85rem;
    }
  }

  .legal-meta {
    display: flex;
    flex-wrap: wrap;
    gap: 1.25rem;
    font-size: 0.8rem;
    color: #cbd5e1;
    padding-bottom: 0.85rem;

    i { color: #38bdf8; margin-right: 0.3rem; }
    a { color: #38bdf8; text-decoration: none; &:hover { text-decoration: underline; } }
  }
}

.legal-card {
  background: rgba(15, 23, 42, 0.68);
  border: 1px solid rgba(148, 163, 184, 0.14);
  border-radius: 0.9rem;
  padding: 1.35rem 1.5rem;

  h2 {
    margin: 0 0 0.8rem;
    font-size: 1.05rem;
    font-weight: 700;
    color: #f1f5f9;
    display: flex;
    align-items: center;
    gap: 0.5rem;

    i { color: #818cf8; }
  }

  p, li {
    font-size: 0.875rem;
    line-height: 1.65;
    color: #cbd5e1;
  }

  p { margin: 0; }
  ul { margin: 0; padding-left: 1.25rem; display: flex; flex-direction: column; gap: 0.5rem; }
  a { color: #38bdf8; text-decoration: underline; text-underline-offset: 2px; }
}
</style>
