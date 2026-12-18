# Google OAuth và Vercel

## Google OAuth hiện tại

- GOpsHub dùng client Google hiện tại và xin quyền Workspace ngay trong lần đăng nhập. Google có thể hiện cảnh báo khi ứng dụng xin quyền nhạy cảm hoặc hạn chế chưa được xác minh. [Cảnh báo ứng dụng chưa xác minh](https://support.google.com/googleapi/answer/7454865)
- Callback production là `https://gwpa.thienhn.io.vn/api/v1/auth/google-callback`. URI mà GOpsHub gửi phải khớp chính xác callback đã đăng ký trong Google Cloud. [Redirect URI của web server OAuth](https://developers.google.com/identity/protocols/oauth2/web-server)

## Phạm vi build của Vercel

- Khóa một dòng là `ignoreCommand` trong `vercel.json`. Vercel chạy từ **Root Directory** của project. Mã thoát `0` bỏ qua build và `1` tiếp tục build. Với Root Directory `src/frontend`, giới hạn Git diff vào `./`. [Cấu hình Vercel JSON](https://vercel.com/docs/project-configuration/vercel-json#ignorecommand) · [Ignored Build Step](https://vercel.com/docs/project-configuration/project-settings#ignored-build-step)
- Dùng `VERCEL_GIT_PREVIOUS_SHA`, commit triển khai thành công gần nhất của cùng project và branch, để xét tất cả thay đổi frontend kể từ bản đang chạy. Vercel có thể clone nông 10 commit, nên tiếp tục build nếu thiếu mốc so sánh hoặc Git không đọc được commit đó. Dùng **Redeploy** với tùy chọn **Use project's Ignore Build Step** bỏ chọn khi cần tạo bản mới vì lý do ngoài Git, như đổi biến môi trường. [Mốc commit Vercel](https://vercel.com/docs/environment-variables/system-environment-variables#vercel_git_previous_sha) · [Shallow clone của Vercel](https://vercel.com/docs/builds/configure-a-build) · [Redeploy và Ignored Build Step](https://vercel.com/docs/project-configuration/project-settings#ignore-build-step-on-redeploy)
- Build bị hủy bởi Ignored Build Step vẫn tính vào giới hạn deployment và build đồng thời. Tính năng **Skip unaffected projects** tự động của Vercel chạy trước bước này và dành cho cấu hình GitHub monorepo có workspace npm, Yarn, pnpm hoặc Bun. Frontend GOpsHub ở Vercel, còn backend .NET được triển khai riêng. `ignoreCommand` chỉ điều khiển project Vercel chứa file cấu hình. [Điều kiện và hạn mức monorepo](https://vercel.com/docs/monorepos#when-does-a-monorepo-build-occur) · [Cập nhật về deployment rate limit](https://vercel.com/changelog/skipped-monorepo-deployments-no-longer-count-against-limits)
