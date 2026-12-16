# Kế hoạch Triển khai: Làm mới Token (Refresh Token)

## 1. Tổng quan
Tính năng cho phép người dùng làm mới JWT Access Token đã hết hạn bằng Refresh Token hợp lệ thông qua cơ chế **Refresh Token Rotation** và kiểm tra **Token Version** nhằm đảm bảo bảo mật, ngăn chặn tái sử dụng token cũ.

## 2. API Endpoint Specification
- **Method**: `POST`
- **URL**: `/api/v1/auth/refresh`
- **Authentication**: Không yêu cầu JWT hợp lệ (Public, xác thực qua `AccessToken` đã hết hạn + `RefreshToken`)
- **Request Body**: `RefreshTokenRequest`
  ```json
  {
    "accessToken": "ey...",
    "refreshToken": "rf..."
  }
  ```
- **Response Body**: `Response<TokenModel>`
  - Thành công:
    ```json
    {
      "result": 1,
      "data": {
        "accessToken": "ey...",
        "refreshToken": "rf_new...",
        "tokenType": "Bearer",
        "expiresIn": 30
      },
      "message": "Token refreshed successfully"
    }
    ```
  - Thất bại (Token không hợp lệ, đã sử dụng, bị thu hồi, hết hạn hoặc sai version):
    ```json
    {
      "result": 0,
      "data": null,
      "message": "Invalid refresh token"
    }
    ```

## 3. Các thực thể Database liên quan (Database Entities)
- **Authentication**: Lưu trữ lịch sử Refresh Token theo từng phiên bản (`Version`).
  - `UserId`: ID người dùng sở hữu token.
  - `HashRefreshToken`: Giá trị băm (BCrypt) của Refresh Token.
  - `Version`: Số phiên bản tăng dần (`Version + 1` mỗi lần rotate).
  - `ExpriredDate`: Thời điểm hết hạn Refresh Token (mặc định 7 ngày).
  - `IsUsed`: Đánh dấu Refresh Token đã được sử dụng.
  - `IsRevoked`: Đánh dấu Refresh Token đã bị thu hồi (ví dụ khi phát hiện tái sử dụng).
- **User**: Xác thực người dùng tồn tại trong hệ thống.

## 4. Quy trình xử lý & Nghiệp vụ (Business Logic & Workflow)
1. Nhận yêu cầu làm mới token qua `AuthController.RefreshToken`.
2. Gửi `RefreshTokenCommand` thông qua MediatR.
3. Trong Handler (`RefreshTokenCommandHandler`):
   - Giải mã `AccessToken` (bỏ qua kiểm tra hết hạn `ValidateLifetime = false`) bằng `ITokenService.GetPrincipalFromExpiredToken` để lấy `UserId` và `Version`. Nếu không hợp lệ, trả về `"Invalid token"`.
   - Tìm `User` theo `UserId` qua `IUserRepository.GetOne`. Nếu không thấy, trả về `"User not found"`.
   - Lấy bản ghi `Authentication` mới nhất của user (sắp xếp theo `Version` giảm dần) qua `IAuthenticationRepository.GetOne`.
   - Kiểm tra `HashRefreshToken` bằng `IHashPassword.VerifyPassword`. Nếu sai, trả về `"Invalid refresh token"`.
   - Nếu `IsUsed == true` hoặc `IsRevoked == true`: đánh dấu `IsRevoked = true`, lưu DB và trả về `"Refresh token has been used or revoked"`.
   - Kiểm tra `ExpriredDate <= DateTime.UtcNow`. Nếu hết hạn, trả về `"Refresh token has expired"`.
   - Đối chiếu `Version` từ Access Token với `authentication.Version`. Nếu lệch, trả về `"Token version mismatch"`.
   - **Rotate Refresh Token**:
     - Đánh dấu bản ghi cũ `IsUsed = true` và cập nhật qua `IAuthenticationRepository.Update`.
     - Tăng `newVersion = authentication.Version + 1`.
     - Sinh `newAccessToken` (kèm `newVersion`) và `newRefreshToken`.
     - Băm `newRefreshToken` và lưu bản ghi `Authentication` mới với `ExpriredDate = DateTime.UtcNow.AddDays(7)`.
     - Lưu thay đổi qua `IUnitOfWork.SaveChangesAsync`.
   - Trả về `TokenModel` mới.

## 5. Cấu trúc mã nguồn chi tiết
- **Presentation Layer**:
  - [AuthController.cs](file:///d:/CRM/Presentation/Controllers/AuthController.cs)
- **Application Layer**:
  - [RefreshTokenCommand.cs](file:///d:/CRM/Application/Features/Authentication/Command/RefreshTokenCommand.cs)
  - [IAuthenticationRepository.cs](file:///d:/CRM/Application/Repositories/IAuthenticationRepository.cs)
- **Domain Layer**:
  - [Authentication.cs](file:///d:/CRM/Domain/Entities/Authentication.cs)
  - [RefreshTokenRequest.cs](file:///d:/CRM/Domain/Models/DTO/Authentication/RefreshTokenRequest.cs)
  - [TokenModel.cs](file:///d:/CRM/Domain/Models/Common/TokenModel.cs)
  - [TokenParseInfo.cs](file:///d:/CRM/Domain/Models/Common/TokenParseInfo.cs)
- **Infrastructure Layer**:
  - [TokenService.cs](file:///d:/CRM/Infrastructure/Services/TokenService.cs)
  - [HashingService.cs](file:///d:/CRM/Infrastructure/Services/HashingService.cs)
- **Persistence Layer**:
  - [AuthenticationRepository.cs](file:///d:/CRM/Persistence/Repositories/AuthenticationRepository.cs)
  - [20261216024540_Authentication.cs](file:///d:/CRM/Persistence/Migrations/20261216024540_Authentication.cs)

## 6. Kịch bản Kiểm thử (Test Cases)
- **TC1: Làm mới token thành công**: Truyền `AccessToken` (còn hạn hoặc đã hết hạn) và `RefreshToken` hợp lệ → trả về cặp token mới, bản ghi cũ `IsUsed = true`, bản ghi mới `Version = Version + 1`.
- **TC2: Phát hiện tái sử dụng Refresh Token (Token Reuse)**: Gửi lại `RefreshToken` đã dùng (`IsUsed = true`) → hệ thống thu hồi (`IsRevoked = true`) và trả về lỗi.
- **TC3: Sai Refresh Token hoặc sai Access Token**: Trả về lỗi tương ứng (`Invalid token` / `Invalid refresh token`).
- **TC4: Refresh Token hết hạn**: `ExpriredDate <= DateTime.UtcNow` → trả về `"Refresh token has expired"`.
- **TC5: Sai Token Version**: `Version` trong Access Token không khớp với bản ghi `Authentication` mới nhất → trả về `"Token version mismatch"`.
