<template>
  <article class="legal-page">
    <header class="legal-header">
      <div class="legal-eyebrow">
        <i class="pi pi-shield"></i>
        <span>PRIVACY POLICY • GOOGLE API DATA DISCLOSURE</span>
      </div>
      <h1>Chính sách Bảo mật (Privacy Policy)</h1>
      <p class="legal-lead">
        G-Ops Hub là trợ lý tự động hóa cá nhân cho Google Workspace (Gmail, Calendar, Drive, Sheets, Tasks).
        Tài liệu này mô tả rõ dữ liệu nào được truy cập, cách lưu trữ và cách bạn thu hồi quyền bất cứ lúc nào.
      </p>
      <div class="legal-meta">
        <span><i class="pi pi-calendar"></i> Cập nhật: 12/12/2026</span>
        <span><i class="pi pi-envelope"></i> Liên hệ: <a href="mailto:hnt.vn.vn@gmail.com">hnt.vn.vn@gmail.com</a></span>
      </div>
    </header>

    <section class="legal-card">
      <h2><i class="pi pi-user"></i> 1. Phạm vi người dùng &amp; Dữ liệu thu thập</h2>
      <p>
        Hệ thống chỉ phục vụ duy nhất tài khoản quản trị viên được cấu hình (<code>ADMIN_EMAIL</code>).
        Không cho phép người dùng lạ đăng ký, không thu thập dữ liệu quảng cáo, và không theo dõi hành vi khách vãng lai ở trang lịch công khai (<code>/public/calendar</code> chỉ đọc khung giờ Bận/Rảnh).
      </p>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-google"></i> 2. Quyền truy cập Google Workspace (OAuth Scopes)</h2>
      <div class="scope-table-wrap">
        <table class="scope-table">
          <thead>
            <tr>
              <th>Dịch vụ</th>
              <th>Scope</th>
              <th>Mục đích sử dụng duy nhất</th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <td>Identity</td>
              <td><code>openid</code>, <code>email</code>, <code>profile</code></td>
              <td>Xác thực danh tính quản trị viên và hiển thị tên/ảnh đại diện trên Cockpit.</td>
            </tr>
            <tr>
              <td>Gmail</td>
              <td><code>gmail.modify</code></td>
              <td>Dọn email rác theo quy tắc đã duyệt (chuyển vào Thùng rác 30 ngày, không xóa vĩnh viễn), tạo bản nháp trả lời AI, đọc email ngân hàng và lịch hẹn.</td>
            </tr>
            <tr>
              <td>Calendar</td>
              <td><code>calendar</code></td>
              <td>Đồng bộ lịch làm việc, tạo sự kiện sau khi người dùng xác nhận và hiển thị khung giờ Bận/Rảnh công khai (ẩn chi tiết riêng tư).</td>
            </tr>
            <tr>
              <td>Drive &amp; Sheets</td>
              <td><code>drive</code>, <code>spreadsheets</code></td>
              <td>Giám sát thư mục được chọn trong Drive Guard, cách ly tệp nghi vấn vào <em>G-Ops Quarantine</em>, và ghi sổ giao dịch tài chính vào Google Sheets.</td>
            </tr>
            <tr>
              <td>Tasks</td>
              <td><code>tasks</code></td>
              <td>Quản lý danh sách công việc và subtask đồng bộ hai chiều với Google Tasks.</td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-lock"></i> 3. Lưu trữ, Mã hóa &amp; Xử lý AI</h2>
      <ul>
        <li>
          <strong>Mã hóa Token OAuth:</strong> Google Access Token và Refresh Token được mã hóa bằng thuật toán AES (<code>TokenEncryptionService</code>) trước khi lưu trong MongoDB.
        </li>
        <li>
          <strong>Xử lý qua Gemini AI:</strong> Chỉ nội dung cần thiết (tiêu đề, người gửi, đoạn trích email) được gửi tới Google Gemini API để phân loại thư rác, trích xuất lịch hẹn, hoặc bóc tách giao dịch. Dữ liệu không được dùng để bán hoặc chia sẻ cho bên thứ ba.
        </li>
        <li>
          <strong>Lưu giữ &amp; Tự động dọn log:</strong> Nhật ký vận hành (<code>cleanup_logs</code>, <code>email_action_logs</code>, <code>drive_audit_logs</code>) và bản ghi đã xử lý xong tự động hết hạn hoặc được dọn dẹp sau <strong>30 ngày</strong>.
        </li>
        <li>
          <strong>Kênh thông báo:</strong> Khi chủ sở hữu bật Telegram, Discord hoặc Messenger, kênh đã chọn nhận nội dung báo cáo và cảnh báo. Tùy loại cảnh báo, nội dung có thể gồm tiêu đề thư hoặc số liệu thu chi. Tin Messenger được gửi riêng cho tài khoản chủ sở hữu đã cấu hình và có đường dẫn đến trang tổng quan.
        </li>
      </ul>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-check-square"></i> 4. Tuân thủ Google API Services User Data Policy</h2>
      <p>
        Việc G-Ops Hub sử dụng và truyền tải thông tin nhận được từ Google APIs tuân thủ nghiêm ngặt
        <a href="https://developers.google.com/terms/api-services-user-data-policy" target="_blank" rel="noopener noreferrer">
          Google API Services User Data Policy
        </a>, bao gồm yêu cầu về <strong>Limited Use</strong>.
      </p>
    </section>

    <section class="legal-card">
      <h2><i class="pi pi-ban"></i> 5. Thu hồi quyền &amp; Xóa dữ liệu</h2>
      <p>
        Bạn có thể thu hồi quyền truy cập của G-Ops Hub bất kỳ lúc nào tại
        <a href="https://myaccount.google.com/permissions" target="_blank" rel="noopener noreferrer">Google Account Permissions</a>.
        Khi token bị thu hồi, các tác vụ tự động nền sẽ lập tức dừng truy cập Google và yêu cầu đăng nhập lại.
        Mọi yêu cầu xóa toàn bộ dữ liệu trong cơ sở dữ liệu có thể liên hệ trực tiếp qua <a href="mailto:hnt.vn.vn@gmail.com">hnt.vn.vn@gmail.com</a>.
      </p>
    </section>
  </article>
</template>

<script setup lang="ts">
// Public privacy policy page for Google OAuth consent verification and transparency.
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

  code {
    background: rgba(99, 102, 241, 0.14);
    border: 1px solid rgba(99, 102, 241, 0.25);
    color: #c7d2fe;
    padding: 0.1rem 0.35rem;
    border-radius: 0.3rem;
    font-size: 0.8rem;
  }

  a { color: #38bdf8; text-decoration: underline; text-underline-offset: 2px; }
}

.scope-table-wrap {
  overflow-x: auto;
}

.scope-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 0.825rem;

  th, td {
    text-align: left;
    padding: 0.65rem 0.75rem;
    border-bottom: 1px solid rgba(148, 163, 184, 0.12);
    vertical-align: top;
    color: #cbd5e1;
  }

  th {
    color: #94a3b8;
    font-size: 0.74rem;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    font-weight: 700;
  }
}
</style>
