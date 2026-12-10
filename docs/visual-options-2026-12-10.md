# 대체 초안 V3.1 연동 · Windows 1.0.10

기준: [V3.1 API 명세](https://app.notion.com/p/3f743813bc2e80efbb63de541bb3702a), [설명 유형 목록](https://app.notion.com/p/42243813bc2e8118880beeaaaa7aa774). 2026년 12월 10일 확인.

기존 1.0.9에는 번호 기반 `visualOptions` 조회·저장과 `GET /api/users/visual-options` 연동이 들어 있다. 1.0.10은 카탈로그의 `displayOrder`를 반영한다. 갈래 안에서 양수 순위를 오름차순으로 표시하고, 0 또는 필드가 없는 항목은 뒤에 받은 순서대로 표시한다. 같은 순위도 받은 순서를 유지한다. 번호와 이름은 서버 값을 그대로 사용한다.

표시 순서가 바뀌어도 저장된 `defaultOption`과 기존 문서의 선택은 유지한다. `defaultOption: 0`은 AI 기본값이며, 임의로 첫 항목의 번호로 덮어쓰지 않는다. 빈 `options`는 제한 없음이다.

## 계약 확인

| 경로 | 확인 사항 |
| --- | --- |
| GET `/api/users/visual-options` | Bearer 인증, 순위 정렬, 이전 응답에서 순위 필드 생략 허용 |
| GET · PUT `/api/users/braille-options` | 번호와 기본값 보존, 빈 맵의 명시적 전체 초기화 |
| GET · POST · PATCH `/api/users/braille-forms` | 양식 목록·생성·수정에서 번호 보존, 전체 맵 교체 |
| POST `/api/jobs` | `formId`와 JSON multipart `visualOptions` 전송 |
| GET `/api/jobs/{jobId}/options` | 계정·양식에서 상속된 서버의 최종 옵션 복원 |
| POST `/api/jobs/{jobId}/save` | 번호 전송, 양식 변경 시 이전 갈래를 빈 배열로 지워 갈래별 병합에 대응 |
| 로컬 `.smj` | 번호, 기본값, 제한 없음 설정 보존 |

번호 맵이 있는 요청에는 예전 이름 기반 `visualDescriptions`를 함께 보내지 않는다. 기존 서버와 파일의 호환 처리는 유지한다.

## 검증과 운영 경계

- 핵심 검사에 카탈로그 순서, 기본 옵션·양식의 HTTP 계약, 업로드·작업 저장·SMJ 복원 검사를 추가했다.
- Windows UI 검사에 번호 목록의 순서, 선택 복원, 표 5번, 도표 10개 스크롤, 저장 후 재열기와 기본값 복원을 추가했다. 기존 이전 서버 UI 검사도 유지한다.
- 로컬 핵심 검사 135개 통과. 실제 엔진 및 Windows UI 결과는 릴리즈의 Actions 실행에 기록한다.
- 업로드 명세에는 `visualOptions`가 추가되었다고 적혀 있지만, 확인한 BE `dev`의 `JobController`와 운영 공개 OpenAPI에는 이 multipart 바인딩이 없다. 클라이언트는 JSON 필드를 보내며, 실제 적용값은 작업 옵션 조회 응답을 따른다. 업로드 시 임의 덮어쓰기의 운영 적용 여부와 AI 생성 결과는 이번 테스트 서버 검사로 입증하지 않는다.
- 운영 `/api/public/app-version`은 확인 시점에 1.0.5를 안내한다. 기존 릴리즈처럼 GitHub의 MSI·ZIP 공개와 운영 관리자 업데이트 정보 등록은 별개다.
